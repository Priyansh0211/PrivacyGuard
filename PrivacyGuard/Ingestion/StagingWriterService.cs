using System.Data;
using Microsoft.Data.SqlClient;

namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// Thread 1. RAM channel -> staging database, with SqlBulkCopy inside one transaction per chunk.
    /// A chunk is either fully on disk or not at all; only then is its PersistedTask completed (and the sender may answer 202).
    /// </summary>
    public sealed class StagingWriterService : BackgroundService
    {
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<StagingWriterService> _logger;

        public StagingWriterService(IChunkIngestionPipeline pipeline, IngestionRuntime runtime, ILogger<StagingWriterService> logger)
        {
            _pipeline = pipeline;
            _runtime = runtime;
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

                await foreach (var chunk in _pipeline.Reader.ReadAllAsync(stoppingToken))
                {
                    await PersistWithRetryAsync(chunk, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down.
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Staging writer stopped unexpectedly.");
            }
            finally
            {
                // Senders still waiting get an error and will retry: nothing was acknowledged, nothing is lost.
                while (_pipeline.Reader.TryRead(out var pending))
                    pending.MarkFailed(new OperationCanceledException("The server is shutting down; resend this chunk."));
            }
        }

        private async Task PersistWithRetryAsync(IngestionChunk chunk, CancellationToken ct)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await PersistOnceAsync(chunk, ct);
                    chunk.MarkPersisted();
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    chunk.MarkFailed(new OperationCanceledException("The server is shutting down; resend this chunk."));
                    throw;
                }
                catch (IngestionPermanentException ex)
                {
                    chunk.MarkFailed(ex);
                    return;
                }
                catch (SqlException ex) when (ex.Number is 2627 or 2601)
                {
                    // Same ChunkId again (sender retried after a lost answer): the first copy is already on disk.
                    _logger.LogInformation("Chunk {ChunkId} was already staged; treating the repeat as done.", chunk.ChunkId);
                    chunk.MarkPersisted();
                    return;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    _logger.LogWarning(ex, "Staging write failed for chunk {ChunkId} (attempt {Attempt}). Retrying.", chunk.ChunkId, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Staging write failed for chunk {ChunkId}.", chunk.ChunkId);
                    chunk.MarkFailed(ex);
                    return;
                }
            }
        }

        private async Task PersistOnceAsync(IngestionChunk chunk, CancellationToken ct)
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
