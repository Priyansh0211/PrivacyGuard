using System.Data;
using Microsoft.Data.SqlClient;

namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// Thread 2. Claims one pending chunk, validates it, upserts the valid rows into DataPrincipals in one set-based
    /// transaction, and only after that commit removes the chunk from staging. Safe to run as several instances.
    /// </summary>
    public sealed class StagingReaderService : BackgroundService
    {
        private sealed record Claim(Guid ChunkId, Guid JobId, Guid OrganizationId, Guid? OrgUnitId, int Attempts);

        private readonly IngestionRuntime _runtime;
        private readonly IIngestionJobStore _jobs;
        private readonly ILogger<StagingReaderService> _logger;

        public StagingReaderService(IngestionRuntime runtime, IIngestionJobStore jobs, ILogger<StagingReaderService> logger)
        {
            _runtime = runtime;
            _jobs = jobs;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                while (!_runtime.Ready)
                {
                    if (!_runtime.Options.Enabled) return;
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }

                var lastSweep = DateTime.MinValue;
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        if (DateTime.UtcNow - lastSweep > TimeSpan.FromSeconds(60))
                        {
                            await SweepAsync(stoppingToken);
                            lastSweep = DateTime.UtcNow;
                        }

                        var claim = await ClaimNextChunkAsync(stoppingToken);
                        if (claim == null)
                        {
                            await Task.Delay(_runtime.Options.ReaderIdleDelayMs, stoppingToken);
                            continue;
                        }

                        await ProcessClaimedAsync(claim, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Staging reader loop error.");
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down. A chunk that was mid-way stays "Processing" and is recovered on the next start.
            }
        }

        // ---------------------------------------------------------------- claim

        private async Task<Claim?> ClaimNextChunkAsync(CancellationToken ct)
        {
            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using var cmd = new SqlCommand(
@";WITH pending AS (
      SELECT TOP (1) ChunkId, JobId, OrganizationId, OrgUnitId, Status, ClaimedAtUtc, Attempts
      FROM dbo.IngestionChunks WITH (UPDLOCK, READPAST, ROWLOCK)
      WHERE Status = 0 AND Attempts < @max
      ORDER BY CreatedAtUtc)
  UPDATE pending SET Status = 1, ClaimedAtUtc = SYSUTCDATETIME(), Attempts = Attempts + 1
  OUTPUT inserted.ChunkId, inserted.JobId, inserted.OrganizationId, inserted.OrgUnitId, inserted.Attempts;", conn);
            cmd.Parameters.AddWithValue("@max", _runtime.Options.MaxChunkAttempts);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            return new Claim(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.GetInt32(4));
        }

        // ---------------------------------------------------------------- process

        private async Task ProcessClaimedAsync(Claim claim, CancellationToken ct)
        {
            try
            {
                var staged = await ReadStagedRowsAsync(claim.ChunkId, ct);

                var valid = new List<CleanRow>(staged.Count);
                var failures = new List<(long TempId, string Message)>();
                foreach (var row in staged)
                {
                    if (IngestionRowValidator.TryClean(row, out var clean, out var error)) valid.Add(clean!);
                    else failures.Add((row.TempId, error ?? "Invalid row."));
                }

                var unique = IngestionRowValidator.Deduplicate(valid);

                var inserted = 0;
                var updated = 0;
                if (unique.Count > 0)
                    (inserted, updated) = await MergeIntoMainAsync(claim, unique, ct);

                // The main-database commit succeeded. Only now is the staged copy removed.
                await FinalizeStagingAsync(claim, failures, inserted, updated, ct);
                await _jobs.TryCompleteAsync(claim.JobId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Chunk {ChunkId} failed (attempt {Attempt}).", claim.ChunkId, claim.Attempts);
                await ReleaseAsync(claim, ex);
            }
        }

        private async Task<List<StagedRow>> ReadStagedRowsAsync(Guid chunkId, CancellationToken ct)
        {
            var rows = new List<StagedRow>();
            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using var cmd = new SqlCommand(
@"SELECT TempId, ExternalReferenceId, FullName, Email, PhoneNumber, ConsumerNo, DateOfBirth, Class, PreferredLocale
  FROM dbo.TempDataPrincipals WHERE ChunkId = @c AND Status = 0 ORDER BY TempId;", conn);
            cmd.Parameters.AddWithValue("@c", chunkId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new StagedRow
                {
                    TempId = reader.GetInt64(0),
                    ExternalReferenceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                    FullName = reader.IsDBNull(2) ? null : reader.GetString(2),
                    Email = reader.IsDBNull(3) ? null : reader.GetString(3),
                    PhoneNumber = reader.IsDBNull(4) ? null : reader.GetString(4),
                    ConsumerNo = reader.IsDBNull(5) ? null : reader.GetString(5),
                    DateOfBirth = reader.IsDBNull(6) ? null : reader.GetString(6),
                    Class = reader.IsDBNull(7) ? null : reader.GetString(7),
                    PreferredLocale = reader.IsDBNull(8) ? null : reader.GetString(8)
                });
            }
            return rows;
        }

        // ---------------------------------------------------------------- main database upsert

        private async Task<(int Inserted, int Updated)> MergeIntoMainAsync(Claim claim, List<CleanRow> rows, CancellationToken ct)
        {
            await using var conn = await _runtime.OpenMainAsync(ct);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

            Guid? roleId;
            await using (var roleCmd = new SqlCommand(IngestionMainSql.FindPrincipalRole, conn, tx))
            {
                roleCmd.Parameters.AddWithValue("@org", claim.OrganizationId);
                var value = await roleCmd.ExecuteScalarAsync(ct);
                roleId = value is Guid g ? g : null;
            }

            await Exec(conn, tx, IngestionMainSql.CreateIncoming, claim, roleId, ct);

            using (var table = BuildIncomingTable(rows))
            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx))
            {
                bulk.DestinationTableName = "#IncomingBatch";
                bulk.BatchSize = rows.Count;
                bulk.BulkCopyTimeout = 120;
                foreach (DataColumn column in table.Columns)
                    bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                await bulk.WriteToServerAsync(table, ct);
            }

            await Exec(conn, tx, IngestionMainSql.MatchByExternalReference, claim, roleId, ct);
            await Exec(conn, tx, IngestionMainSql.MatchByEmail, claim, roleId, ct);
            var updated = await Exec(conn, tx, IngestionMainSql.UpdateExisting, claim, roleId, ct);
            var inserted = await Exec(conn, tx, IngestionMainSql.InsertNew, claim, roleId, ct);

            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Mobile", "Mobile", "CASE WHEN b.MatchId IS NULL THEN 1 ELSE 0 END"), claim, roleId, ct);
            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Email", "Email", "0"), claim, roleId, ct);
            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Consumer No", "ConsumerNo", "0"), claim, roleId, ct);

            await Exec(conn, tx, IngestionMainSql.DropIncoming, claim, roleId, ct);
            await tx.CommitAsync(ct);
            return (inserted, updated);
        }

        private static async Task<int> Exec(SqlConnection conn, SqlTransaction tx, string sql, Claim claim, Guid? roleId, CancellationToken ct)
        {
            await using var cmd = new SqlCommand(sql, conn, tx) { CommandTimeout = 180 };
            if (sql.Contains("@org", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = claim.OrganizationId });
            if (sql.Contains("@unit", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@unit", SqlDbType.UniqueIdentifier) { Value = (object?)claim.OrgUnitId ?? DBNull.Value });
            if (sql.Contains("@role", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@role", SqlDbType.UniqueIdentifier) { Value = (object?)roleId ?? DBNull.Value });
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        private static DataTable BuildIncomingTable(List<CleanRow> rows)
        {
            var table = new DataTable();
            table.Columns.Add("RowNo", typeof(int));
            table.Columns.Add("PrincipalKey", typeof(Guid));
            table.Columns.Add("ExternalReferenceId", typeof(string));
            table.Columns.Add("Email", typeof(string));
            table.Columns.Add("FullName", typeof(string));
            table.Columns.Add("Mobile", typeof(string));
            table.Columns.Add("ConsumerNo", typeof(string));
            table.Columns.Add("DateOfBirth", typeof(DateTime));
            table.Columns.Add("Class", typeof(string));
            table.Columns.Add("PreferredLocale", typeof(string));

            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                table.Rows.Add(
                    i + 1, r.PrincipalKey,
                    (object?)r.ExternalReferenceId ?? DBNull.Value,
                    (object?)r.Email ?? DBNull.Value,
                    (object?)r.FullName ?? DBNull.Value,
                    (object?)r.Mobile ?? DBNull.Value,
                    (object?)r.ConsumerNo ?? DBNull.Value,
                    (object?)r.DateOfBirth ?? DBNull.Value,
                    (object?)r.Class ?? DBNull.Value,
                    (object?)r.PreferredLocale ?? DBNull.Value);
            }
            return table;
        }

        // ---------------------------------------------------------------- staging cleanup

        private async Task FinalizeStagingAsync(Claim claim, List<(long TempId, string Message)> failures, int inserted, int updated, CancellationToken ct)
        {
            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

            if (failures.Count > 0)
            {
                await using (var create = new SqlCommand("CREATE TABLE #Failed (TempId BIGINT NOT NULL PRIMARY KEY, Msg NVARCHAR(500) NOT NULL);", conn, tx))
                    await create.ExecuteNonQueryAsync(ct);

                using (var table = new DataTable())
                {
                    table.Columns.Add("TempId", typeof(long));
                    table.Columns.Add("Msg", typeof(string));
                    foreach (var f in failures) table.Rows.Add(f.TempId, f.Message.Length > 500 ? f.Message.Substring(0, 500) : f.Message);

                    using var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "#Failed", BatchSize = failures.Count };
                    bulk.ColumnMappings.Add("TempId", "TempId");
                    bulk.ColumnMappings.Add("Msg", "Msg");
                    await bulk.WriteToServerAsync(table, ct);
                }

                // Poison-pill quarantine: bad rows stay behind with Status = 2, the rest of the chunk is not affected.
                await using var quarantine = new SqlCommand(
                    "UPDATE t SET Status = 2, ErrorMessage = f.Msg FROM dbo.TempDataPrincipals t JOIN #Failed f ON f.TempId = t.TempId;", conn, tx);
                await quarantine.ExecuteNonQueryAsync(ct);
            }

            await using (var delete = new SqlCommand(
                "DELETE FROM dbo.TempDataPrincipals WHERE ChunkId = @c AND Status = 0; DELETE FROM dbo.IngestionChunks WHERE ChunkId = @c;", conn, tx)
            { CommandTimeout = 120 })
            {
                delete.Parameters.AddWithValue("@c", claim.ChunkId);
                await delete.ExecuteNonQueryAsync(ct);
            }

            await using (var counters = new SqlCommand(
                "UPDATE dbo.IngestionJobs SET TotalInserted = TotalInserted + @i, TotalUpdated = TotalUpdated + @u, TotalFailed = TotalFailed + @f WHERE JobId = @j;", conn, tx))
            {
                counters.Parameters.AddWithValue("@i", (long)inserted);
                counters.Parameters.AddWithValue("@u", (long)updated);
                counters.Parameters.AddWithValue("@f", (long)failures.Count);
                counters.Parameters.AddWithValue("@j", claim.JobId);
                await counters.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        private async Task ReleaseAsync(Claim claim, Exception error)
        {
            try
            {
                await using var conn = await _runtime.OpenStagingAsync(CancellationToken.None);
                var dead = claim.Attempts >= _runtime.Options.MaxChunkAttempts;
                await using (var cmd = new SqlCommand("UPDATE dbo.IngestionChunks SET Status = @s WHERE ChunkId = @c;", conn))
                {
                    cmd.Parameters.AddWithValue("@s", (byte)(dead ? 3 : 0));
                    cmd.Parameters.AddWithValue("@c", claim.ChunkId);
                    await cmd.ExecuteNonQueryAsync();
                }

                if (dead)
                    await _jobs.FailJobAsync(claim.JobId, "A chunk failed too many times: " + error.Message, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not release chunk {ChunkId}. The stale-claim sweep will recover it.", claim.ChunkId);
            }
        }

        private async Task SweepAsync(CancellationToken ct)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-Math.Max(1, _runtime.Options.StaleClaimMinutes));

            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using (var cmd = new SqlCommand(
@"UPDATE dbo.IngestionChunks SET Status = 3
  WHERE Status IN (0, 1) AND Attempts >= @max AND (Status = 0 OR ClaimedAtUtc < @cutoff);
  UPDATE dbo.IngestionChunks SET Status = 0 WHERE Status = 1 AND ClaimedAtUtc < @cutoff;", conn))
            {
                cmd.Parameters.AddWithValue("@max", _runtime.Options.MaxChunkAttempts);
                cmd.Parameters.Add(new SqlParameter("@cutoff", SqlDbType.DateTime2) { Value = cutoff });
                await cmd.ExecuteNonQueryAsync(ct);
            }

            var deadJobs = new List<Guid>();
            await using (var find = new SqlCommand("SELECT DISTINCT JobId FROM dbo.IngestionChunks WHERE Status = 3;", conn))
            await using (var reader = await find.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct)) deadJobs.Add(reader.GetGuid(0));
            }

            foreach (var jobId in deadJobs)
                await _jobs.FailJobAsync(jobId, "A chunk could not be processed after repeated attempts.", ct);
        }
    }
}
