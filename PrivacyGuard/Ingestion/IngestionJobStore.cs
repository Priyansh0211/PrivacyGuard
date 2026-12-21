using Microsoft.Data.SqlClient;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Ingestion
{
    public interface IIngestionJobStore
    {
        Task<Guid> CreateJobAsync(Guid organizationId, Guid? orgUnitId, string sourceSystem, string channel,
            Guid? dataSourceId, string? sourceDetail, CancellationToken cancellationToken);

        Task<IngestionJobInfo?> GetJobAsync(Guid jobId, CancellationToken cancellationToken);

        /// <summary>No more chunks will come for this job. The job ends when the last staged chunk is merged.</summary>
        Task MarkAllChunksReceivedAsync(Guid jobId, CancellationToken cancellationToken);

        /// <summary>Ends the job if everything arrived and nothing is left in the queue. Returns the job when it just ended.</summary>
        Task<IngestionJobInfo?> TryCompleteAsync(Guid jobId, CancellationToken cancellationToken);

        Task FailJobAsync(Guid jobId, string message, CancellationToken cancellationToken);

        /// <summary>Newest jobs of one organisation (for the admin screen).</summary>
        Task<List<IngestionJobInfo>> GetRecentJobsAsync(Guid organizationId, int take, CancellationToken cancellationToken);

        Task<bool> HasRunningJobForDataSourceAsync(Guid dataSourceId, CancellationToken cancellationToken);

        Task<List<IngestionJobInfo>> GetRunningJobsAsync(string channel, CancellationToken cancellationToken);

        Task<List<IngestionFailureRow>> GetFailuresAsync(Guid jobId, int page, int pageSize, CancellationToken cancellationToken);
    }

    public sealed class IngestionJobStore : IIngestionJobStore
    {
        private const string JobColumns =
            "JobId, OrganizationId, OrgUnitId, SourceSystem, Channel, DataSourceId, SourceDetail, TotalReceived, TotalInserted, " +
            "TotalUpdated, TotalFailed, AllChunksReceived, [Checkpoint], Status, CreatedAtUtc, CompletedAtUtc, ErrorMessage";

        private static readonly string InsertedJobColumns =
            string.Join(", ", JobColumns.Split(',').Select(c => "inserted." + c.Trim()));

        private readonly IngestionRuntime _runtime;
        private readonly IIngestionAuditRecorder _audit;
        private readonly ILogger<IngestionJobStore> _logger;

        public IngestionJobStore(IngestionRuntime runtime, IIngestionAuditRecorder audit, ILogger<IngestionJobStore> logger)
        {
            _runtime = runtime;
            _audit = audit;
            _logger = logger;
        }

        public async Task<Guid> CreateJobAsync(Guid organizationId, Guid? orgUnitId, string sourceSystem, string channel,
            Guid? dataSourceId, string? sourceDetail, CancellationToken cancellationToken)
        {
            _runtime.EnsureReady();
            var jobId = Guid.NewGuid();
            var system = string.IsNullOrWhiteSpace(sourceSystem) ? channel : sourceSystem.Trim();
            if (system.Length > 100) system = system.Substring(0, 100);

            await using (var conn = await _runtime.OpenStagingAsync(cancellationToken))
            await using (var cmd = new SqlCommand(
                "INSERT INTO dbo.IngestionJobs (JobId, OrganizationId, OrgUnitId, SourceSystem, Channel, DataSourceId, SourceDetail) " +
                "VALUES (@j, @o, @u, @s, @c, @d, @det);", conn))
            {
                cmd.Parameters.AddWithValue("@j", jobId);
                cmd.Parameters.AddWithValue("@o", organizationId);
                cmd.Parameters.AddWithValue("@u", (object?)orgUnitId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@s", system);
                cmd.Parameters.AddWithValue("@c", channel);
                cmd.Parameters.AddWithValue("@d", (object?)dataSourceId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@det", (object?)sourceDetail ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            var info = await GetJobAsync(jobId, cancellationToken);
            if (info != null)
            {
                try { await _audit.RecordStartedAsync(info, cancellationToken); }
                catch (Exception ex) { _logger.LogError(ex, "Could not write the audit record for ingestion job {JobId}.", jobId); }
            }
            return jobId;
        }

        public async Task<IngestionJobInfo?> GetJobAsync(Guid jobId, CancellationToken cancellationToken)
        {
            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand($"SELECT {JobColumns} FROM dbo.IngestionJobs WHERE JobId = @j;", conn);
            cmd.Parameters.AddWithValue("@j", jobId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadJob(reader) : null;
        }

        public async Task MarkAllChunksReceivedAsync(Guid jobId, CancellationToken cancellationToken)
        {
            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand("UPDATE dbo.IngestionJobs SET AllChunksReceived = 1 WHERE JobId = @j;", conn);
            cmd.Parameters.AddWithValue("@j", jobId);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IngestionJobInfo?> TryCompleteAsync(Guid jobId, CancellationToken cancellationToken)
        {
            IngestionJobInfo? finished = null;
            await using (var conn = await _runtime.OpenStagingAsync(cancellationToken))
            await using (var cmd = new SqlCommand(
                @"UPDATE j SET
                      Status = CASE WHEN j.TotalFailed > 0 THEN 'CompletedWithErrors' ELSE 'Completed' END,
                      CompletedAtUtc = SYSUTCDATETIME()
                  OUTPUT " + InsertedJobColumns + @"
                  FROM dbo.IngestionJobs j
                  WHERE j.JobId = @j AND j.Status = 'Running' AND j.AllChunksReceived = 1
                    AND NOT EXISTS (SELECT 1 FROM dbo.IngestionChunks c WHERE c.JobId = j.JobId);", conn))
            {
                cmd.Parameters.AddWithValue("@j", jobId);
                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken)) finished = ReadJob(reader);
            }

            if (finished != null) await RecordFinishedSafelyAsync(finished, cancellationToken);
            return finished;
        }

        public async Task FailJobAsync(Guid jobId, string message, CancellationToken cancellationToken)
        {
            if (message.Length > 500) message = message.Substring(0, 500);
            IngestionJobInfo? failed = null;
            await using (var conn = await _runtime.OpenStagingAsync(cancellationToken))
            await using (var cmd = new SqlCommand(
                @"UPDATE dbo.IngestionJobs SET Status = 'Failed', ErrorMessage = @m, CompletedAtUtc = SYSUTCDATETIME()
                  OUTPUT " + InsertedJobColumns + @"
                  WHERE JobId = @j AND Status = 'Running';", conn))
            {
                cmd.Parameters.AddWithValue("@j", jobId);
                cmd.Parameters.AddWithValue("@m", message);
                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken)) failed = ReadJob(reader);
            }

            if (failed != null) await RecordFinishedSafelyAsync(failed, cancellationToken);
        }

        public async Task<List<IngestionJobInfo>> GetRecentJobsAsync(Guid organizationId, int take, CancellationToken cancellationToken)
        {
            take = Math.Clamp(take, 1, 200);
            var list = new List<IngestionJobInfo>();
            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand(
                $"SELECT TOP (@take) {JobColumns} FROM dbo.IngestionJobs WHERE OrganizationId = @o ORDER BY CreatedAtUtc DESC;", conn);
            cmd.Parameters.AddWithValue("@take", take);
            cmd.Parameters.AddWithValue("@o", organizationId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) list.Add(ReadJob(reader));
            return list;
        }

        public async Task<bool> HasRunningJobForDataSourceAsync(Guid dataSourceId, CancellationToken cancellationToken)
        {
            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand(
                "SELECT COUNT(1) FROM dbo.IngestionJobs WHERE DataSourceId = @d AND Status = 'Running';", conn);
            cmd.Parameters.AddWithValue("@d", dataSourceId);
            var count = await cmd.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt32(count) > 0;
        }

        public async Task<List<IngestionJobInfo>> GetRunningJobsAsync(string channel, CancellationToken cancellationToken)
        {
            var list = new List<IngestionJobInfo>();
            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand(
                $"SELECT {JobColumns} FROM dbo.IngestionJobs WHERE Channel = @c AND Status = 'Running' AND AllChunksReceived = 0;", conn);
            cmd.Parameters.AddWithValue("@c", channel);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) list.Add(ReadJob(reader));
            return list;
        }

        public async Task<List<IngestionFailureRow>> GetFailuresAsync(Guid jobId, int page, int pageSize, CancellationToken cancellationToken)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 500);
            var list = new List<IngestionFailureRow>();

            await using var conn = await _runtime.OpenStagingAsync(cancellationToken);
            await using var cmd = new SqlCommand(
                @"SELECT TempId, ExternalReferenceId, Email, ErrorMessage FROM dbo.TempDataPrincipals
                  WHERE JobId = @j AND Status = 2 ORDER BY TempId OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;", conn);
            cmd.Parameters.AddWithValue("@j", jobId);
            cmd.Parameters.AddWithValue("@skip", (page - 1) * pageSize);
            cmd.Parameters.AddWithValue("@take", pageSize);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(new IngestionFailureRow
                {
                    TempId = reader.GetInt64(0),
                    ExternalReferenceId = reader.IsDBNull(1) ? null : reader.GetString(1),
                    // Quarantined rows may hold personal data: never return it unmasked.
                    MaskedEmail = reader.IsDBNull(2) ? null : PiiMaskingHelper.MaskEmail(reader.GetString(2)),
                    ErrorMessage = reader.IsDBNull(3) ? null : reader.GetString(3)
                });
            }
            return list;
        }

        private async Task RecordFinishedSafelyAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            try { await _audit.RecordFinishedAsync(job, cancellationToken); }
            catch (Exception ex) { _logger.LogError(ex, "Could not write the final audit record for ingestion job {JobId}.", job.JobId); }
        }

        private static IngestionJobInfo ReadJob(SqlDataReader r) => new()
        {
            JobId = r.GetGuid(0),
            OrganizationId = r.GetGuid(1),
            OrgUnitId = r.IsDBNull(2) ? null : r.GetGuid(2),
            SourceSystem = r.GetString(3),
            Channel = r.GetString(4),
            DataSourceId = r.IsDBNull(5) ? null : r.GetGuid(5),
            SourceDetail = r.IsDBNull(6) ? null : r.GetString(6),
            TotalReceived = r.GetInt64(7),
            TotalInserted = r.GetInt64(8),
            TotalUpdated = r.GetInt64(9),
            TotalFailed = r.GetInt64(10),
            AllChunksReceived = r.GetBoolean(11),
            Checkpoint = r.IsDBNull(12) ? null : r.GetString(12),
            Status = r.GetString(13),
            CreatedAtUtc = r.GetDateTime(14),
            CompletedAtUtc = r.IsDBNull(15) ? null : r.GetDateTime(15),
            ErrorMessage = r.IsDBNull(16) ? null : r.GetString(16)
        };
    }
}
