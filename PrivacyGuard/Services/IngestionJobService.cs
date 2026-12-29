using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Job rows live in the staging database (repository). Start and end are also written to the main database
    /// through <see cref="IIngestionAuditService"/>; an audit failure is logged and never stops the job.
    /// </summary>
    public sealed class IngestionJobService : IIngestionJobService
    {
        private readonly IIngestionJobRepository _jobs;
        private readonly IngestionRuntime _runtime;
        private readonly IIngestionAuditService _audit;
        private readonly ILogger<IngestionJobService> _logger;

        public IngestionJobService(IIngestionJobRepository jobs, IngestionRuntime runtime, IIngestionAuditService audit,
            ILogger<IngestionJobService> logger)
        {
            _jobs = jobs;
            _runtime = runtime;
            _audit = audit;
            _logger = logger;
        }

        public async Task<Guid> CreateJobAsync(Guid organizationId, Guid? orgUnitId, string sourceSystem, string channel,
            Guid? dataSourceId, string? sourceDetail, CancellationToken cancellationToken)
        {
            _runtime.EnsureReady();
            var jobId = await _jobs.CreateJobAsync(organizationId, orgUnitId, sourceSystem, channel, dataSourceId, sourceDetail, cancellationToken);

            var info = await _jobs.GetJobAsync(jobId, cancellationToken);
            if (info != null)
            {
                try { await _audit.RecordStartedAsync(info, cancellationToken); }
                catch (Exception ex) { _logger.LogError(ex, "Could not write the audit record for ingestion job {JobId}.", jobId); }
            }

            return jobId;
        }

        public Task<IngestionJobInfo?> GetJobAsync(Guid jobId, CancellationToken cancellationToken) =>
            _jobs.GetJobAsync(jobId, cancellationToken);

        public Task MarkAllChunksReceivedAsync(Guid jobId, CancellationToken cancellationToken) =>
            _jobs.MarkAllChunksReceivedAsync(jobId, cancellationToken);

        public async Task<IngestionJobInfo?> TryCompleteAsync(Guid jobId, CancellationToken cancellationToken)
        {
            var finished = await _jobs.TryCompleteAsync(jobId, cancellationToken);
            if (finished != null) await RecordFinishedSafelyAsync(finished, cancellationToken);
            return finished;
        }

        public async Task FailJobAsync(Guid jobId, string message, CancellationToken cancellationToken)
        {
            var failed = await _jobs.FailJobAsync(jobId, message, cancellationToken);
            if (failed != null) await RecordFinishedSafelyAsync(failed, cancellationToken);
        }

        public Task<List<IngestionJobInfo>> GetRecentJobsAsync(Guid organizationId, int take, BranchScope scope, CancellationToken cancellationToken) =>
            _jobs.GetRecentJobsAsync(organizationId, take, scope, cancellationToken);

        public Task<(int Count, List<IngestionJobInfo> Rows)> GetProblemJobsAsync(Guid organizationId, BranchScope scope,
            DateTime sinceUtc, int take, CancellationToken cancellationToken) =>
            _jobs.GetProblemJobsAsync(organizationId, scope, sinceUtc, take, cancellationToken);

        public Task<bool> HasRunningJobForDataSourceAsync(Guid dataSourceId, CancellationToken cancellationToken) =>
            _jobs.HasRunningJobForDataSourceAsync(dataSourceId, cancellationToken);

        public Task<List<IngestionJobInfo>> GetRunningJobsAsync(string channel, CancellationToken cancellationToken) =>
            _jobs.GetRunningJobsAsync(channel, cancellationToken);

        public Task<List<IngestionFailureRow>> GetFailuresAsync(Guid jobId, int page, int pageSize, CancellationToken cancellationToken) =>
            _jobs.GetFailuresAsync(jobId, page, pageSize, cancellationToken);

        private async Task RecordFinishedSafelyAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            try { await _audit.RecordFinishedAsync(job, cancellationToken); }
            catch (Exception ex) { _logger.LogError(ex, "Could not write the final audit record for ingestion job {JobId}.", job.JobId); }
        }
    }
}
