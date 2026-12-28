using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Ingestion job rows in the staging database (plain SQL: the staging database has no EF model).</summary>
    public interface IIngestionJobRepository
    {
        Task<Guid> CreateJobAsync(Guid organizationId, Guid? orgUnitId, string sourceSystem, string channel,
            Guid? dataSourceId, string? sourceDetail, CancellationToken cancellationToken);

        Task<IngestionJobInfo?> GetJobAsync(Guid jobId, CancellationToken cancellationToken);

        /// <summary>No more chunks will come for this job. The job ends when the last staged chunk is merged.</summary>
        Task MarkAllChunksReceivedAsync(Guid jobId, CancellationToken cancellationToken);

        /// <summary>Ends the job if everything arrived and nothing is left in the queue. Returns the job when it just ended.</summary>
        Task<IngestionJobInfo?> TryCompleteAsync(Guid jobId, CancellationToken cancellationToken);

        /// <summary>Marks a running job failed. Returns the job when it just failed, otherwise null.</summary>
        Task<IngestionJobInfo?> FailJobAsync(Guid jobId, string message, CancellationToken cancellationToken);

        /// <summary>Newest jobs of one organisation (for the admin screen).</summary>
        Task<List<IngestionJobInfo>> GetRecentJobsAsync(Guid organizationId, int take, BranchScope scope, CancellationToken cancellationToken);

        /// <summary>Imports that failed or finished with failed rows since a time, newest first, with the full count.</summary>
        Task<(int Count, List<IngestionJobInfo> Rows)> GetProblemJobsAsync(Guid organizationId, BranchScope scope,
            DateTime sinceUtc, int take, CancellationToken cancellationToken);

        Task<bool> HasRunningJobForDataSourceAsync(Guid dataSourceId, CancellationToken cancellationToken);

        Task<List<IngestionJobInfo>> GetRunningJobsAsync(string channel, CancellationToken cancellationToken);

        Task<List<IngestionFailureRow>> GetFailuresAsync(Guid jobId, int page, int pageSize, CancellationToken cancellationToken);
    }
}
