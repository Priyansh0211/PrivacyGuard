using System.Data;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    /// <summary>Plain SQL on the staging database (it has no EF model). SqlBulkCopy for the rows.</summary>
    public sealed class IngestionStagingRepository : IIngestionStagingRepository
    {
        private readonly IngestionRuntime _runtime;

        public IngestionStagingRepository(IngestionRuntime runtime)
        {
            _runtime = runtime;
        }

        public async Task<StagedChunkOutcome> SaveChunkAsync(IngestionChunk chunk, CancellationToken ct)
        {
            try
            {
                await SaveOnceAsync(chunk, ct);
                return StagedChunkOutcome.Saved;
            }
            catch (SqlException ex) when (ex.Number is 2627 or 2601)
            {
                // Same ChunkId again (sender retried after a lost answer): the first copy is already on disk.
                return StagedChunkOutcome.AlreadyStaged;
            }
        }

        private async Task SaveOnceAsync(IngestionChunk chunk, CancellationToken ct)
        {
            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

            await using (var meta = new SqlCommand(
                "INSERT INTO dbo.IngestionChunks (ChunkId, JobId, OrganizationId, OrgUnitId, RowsInChunk) VALUES (@c, @j, @o, @u, @n);", conn, tx))
            {
                meta.Parameters.AddWithValue("@c", chunk.ChunkId);
                meta.Parameters.AddWithValue("@j", chunk.JobId);
                meta.Parameters.AddWithValue("@o", chunk.OrganizationId);
                meta.Parameters.AddWithValue("@u", (object?)chunk.OrgUnitId ?? DBNull.Value);
                meta.Parameters.AddWithValue("@n", chunk.Rows.Count);
                await meta.ExecuteNonQueryAsync(ct);
            }

            using (var table = BuildTable(chunk))
            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.TableLock, tx))
            {
                bulk.DestinationTableName = "dbo.TempDataPrincipals";
                bulk.BatchSize = chunk.Rows.Count;
                bulk.BulkCopyTimeout = 120;
                foreach (DataColumn column in table.Columns)
                    bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                await bulk.WriteToServerAsync(table, ct);
            }

            await using (var job = new SqlCommand(
                // CHECKPOINT is a reserved word in T-SQL: as a column name it must be written [Checkpoint].
                "UPDATE dbo.IngestionJobs SET TotalReceived = TotalReceived + @n, [Checkpoint] = COALESCE(@cp, [Checkpoint]) " +
                "WHERE JobId = @j AND Status = 'Running';", conn, tx))
            {
                job.Parameters.AddWithValue("@n", (long)chunk.Rows.Count);
                job.Parameters.AddWithValue("@cp", (object?)chunk.Checkpoint ?? DBNull.Value);
                job.Parameters.AddWithValue("@j", chunk.JobId);
                var rows = await job.ExecuteNonQueryAsync(ct);
                if (rows == 0)
                    throw new IngestionPermanentException("The ingestion job does not exist or is no longer running.");
            }

            await tx.CommitAsync(ct);
        }

        public async Task<IngestionChunkClaim?> ClaimNextChunkAsync(int maxAttempts, CancellationToken ct)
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
            cmd.Parameters.AddWithValue("@max", maxAttempts);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            return new IngestionChunkClaim(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.GetInt32(4));
        }

        public async Task<List<StagedRow>> ReadStagedRowsAsync(Guid chunkId, CancellationToken ct)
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

        public async Task FinalizeChunkAsync(IngestionChunkClaim claim, List<(long TempId, string Message)> failures,
            int inserted, int updated, CancellationToken ct)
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

        public async Task ReleaseChunkAsync(Guid chunkId, bool dead, CancellationToken ct)
        {
            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using var cmd = new SqlCommand("UPDATE dbo.IngestionChunks SET Status = @s WHERE ChunkId = @c;", conn);
            cmd.Parameters.AddWithValue("@s", (byte)(dead ? 3 : 0));
            cmd.Parameters.AddWithValue("@c", chunkId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        public async Task<List<Guid>> SweepStaleChunksAsync(int maxAttempts, DateTime staleBeforeUtc, CancellationToken ct)
        {

            await using var conn = await _runtime.OpenStagingAsync(ct);
            await using (var cmd = new SqlCommand(
@"UPDATE dbo.IngestionChunks SET Status = 3
  WHERE Status IN (0, 1) AND Attempts >= @max AND (Status = 0 OR ClaimedAtUtc < @cutoff);
  UPDATE dbo.IngestionChunks SET Status = 0 WHERE Status = 1 AND ClaimedAtUtc < @cutoff;", conn))
            {
                cmd.Parameters.AddWithValue("@max", maxAttempts);
                cmd.Parameters.Add(new SqlParameter("@cutoff", SqlDbType.DateTime2) { Value = staleBeforeUtc });
                await cmd.ExecuteNonQueryAsync(ct);
            }

            var deadJobs = new List<Guid>();
            await using (var find = new SqlCommand("SELECT DISTINCT JobId FROM dbo.IngestionChunks WHERE Status = 3;", conn))
            await using (var reader = await find.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct)) deadJobs.Add(reader.GetGuid(0));
            }

            return deadJobs;
        }
        private static DataTable BuildTable(IngestionChunk chunk)
        {
            var table = new DataTable();
            table.Columns.Add("JobId", typeof(Guid));
            table.Columns.Add("ChunkId", typeof(Guid));
            table.Columns.Add("OrganizationId", typeof(Guid));
            table.Columns.Add("OrgUnitId", typeof(Guid));
            table.Columns.Add("ExternalReferenceId", typeof(string));
            table.Columns.Add("FullName", typeof(string));
            table.Columns.Add("Email", typeof(string));
            table.Columns.Add("PhoneNumber", typeof(string));
            table.Columns.Add("ConsumerNo", typeof(string));
            table.Columns.Add("DateOfBirth", typeof(string));
            table.Columns.Add("Class", typeof(string));
            table.Columns.Add("PreferredLocale", typeof(string));

            foreach (var row in chunk.Rows)
            {
                table.Rows.Add(
                    chunk.JobId, chunk.ChunkId, chunk.OrganizationId,
                    (object?)chunk.OrgUnitId ?? DBNull.Value,
                    (object?)Limit(row.ExternalReferenceId, 400) ?? DBNull.Value,
                    (object?)Limit(row.FullName, 400) ?? DBNull.Value,
                    (object?)Limit(row.Email, 400) ?? DBNull.Value,
                    (object?)Limit(row.PhoneNumber, 400) ?? DBNull.Value,
                    (object?)Limit(row.ConsumerNo, 400) ?? DBNull.Value,
                    (object?)Limit(row.DateOfBirth, 60) ?? DBNull.Value,
                    (object?)Limit(row.Class, 60) ?? DBNull.Value,
                    (object?)Limit(row.PreferredLocale, 30) ?? DBNull.Value);
            }
            return table;
        }

        // Staging columns are wider than the main table, but still finite. An absurdly long value is cut here and
        // then fails the real length check in the reader (the cut value is longer than the main column allows).
        private static string? Limit(string? value, int max) =>
            value == null ? null : (value.Length <= max ? value : value.Substring(0, max));
    }
}
