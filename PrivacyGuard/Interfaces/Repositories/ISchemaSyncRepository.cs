using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>
    /// Schema sync (Step 5): sync runs, drift findings, and the per-source sync lease that makes sure
    /// only one sync of a source runs at a time, also across servers.
    /// </summary>
    public interface ISchemaSyncRepository
    {
        // ---- Lease on DataSourceConfig ----

        /// <summary>Takes the source's sync lease if it is free or expired. False when another sync holds it.</summary>
        Task<bool> TryClaimLeaseAsync(
            Guid dataSourceId,
            string owner,
            DateTime nowUtc,
            DateTime leaseUntilUtc,
            CancellationToken cancellationToken = default);

        /// <summary>Writes the attempt's result on the source and frees the lease (only if this owner still holds it).</summary>
        Task ReleaseLeaseAsync(
            Guid dataSourceId,
            string owner,
            SyncOutcome outcome,
            string statusText,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        /// <summary>Active direct-mode sources that were scanned once and whose lease is free.</summary>
        Task<List<SyncCandidateRow>> GetSyncCandidatesAsync(
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        // ---- Sync runs ----

        /// <summary>Runs of a source still marked Running were cut short (their server is gone): mark them failed.</summary>
        Task MarkInterruptedRunsAsync(
            Guid dataSourceId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        /// <summary>Saves a new run right away and stops tracking it; returns its id.</summary>
        Task<Guid> StartRunAsync(
            SyncRun run,
            CancellationToken cancellationToken = default);

        Task CompleteRunAsync(
            Guid runId,
            SyncRunStatus status,
            DateTime completedAtUtc,
            SyncRunTotals totals,
            string? errorMessage,
            CancellationToken cancellationToken = default);

        Task<SyncRun?> GetRunAsync(
            Guid runId,
            CancellationToken cancellationToken = default);

        Task<SyncRun?> GetLastRunAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        Task<List<SyncRun>> ListRunsAsync(
            Guid organizationId,
            Guid dataSourceId,
            int take,
            CancellationToken cancellationToken = default);

        Task<int> DeleteRunsCompletedBeforeAsync(
            DateTime cutoffUtc,
            CancellationToken cancellationToken = default);

        // ---- Drift findings ----

        /// <summary>Unresolved findings of a source plus resolved ones whose fingerprint is seen again, tracked.</summary>
        Task<List<SchemaDriftFinding>> GetFindingsForReconcileAsync(
            Guid organizationId,
            Guid dataSourceId,
            List<string> fingerprints,
            CancellationToken cancellationToken = default);

        Task<List<SchemaDriftFinding>> GetFindingsAsync(
            Guid organizationId,
            Guid dataSourceId,
            bool includeResolved,
            CancellationToken cancellationToken = default);

        Task<List<DriftFindingStateRow>> GetUnresolvedFindingStatesAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        Task<List<SchemaDriftFinding>> GetBlockingFindingsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>One finding, tracked.</summary>
        Task<SchemaDriftFinding?> GetFindingForUpdateAsync(
            Guid organizationId,
            Guid findingId,
            CancellationToken cancellationToken = default);

        void AddFinding(SchemaDriftFinding finding);

        /// <summary>Forgets every tracked entity (the scan and suggestion steps saved their own work already).</summary>
        void ClearTracking();

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }
}
