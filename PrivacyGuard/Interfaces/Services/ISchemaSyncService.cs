using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ISchemaSyncService
    {
        /// <summary>
        /// One full sync of a source: re-scan tables (Step 2), refresh column suggestions without reading
        /// row values (Step 3), then compare the live schema with the approved mapping version (Step 4).
        /// Records a SyncRun. Throws <see cref="SyncAlreadyRunningException"/> if another sync holds the source.
        /// </summary>
        Task<SchemaSyncResult> SyncAsync(
            Guid organizationId, Guid dataSourceId, SyncTrigger trigger, Guid? userId, CancellationToken cancellationToken = default);

        /// <summary>Sources whose next scheduled sync is due, most overdue first (used by the background worker).</summary>
        Task<List<DueSyncSource>> GetDueSourcesAsync(DateTime nowUtc, int max, CancellationToken cancellationToken = default);

        /// <summary>Deletes sync run records older than SchemaSync:RunRetentionDays.</summary>
        Task<int> PruneOldRunsAsync(CancellationToken cancellationToken = default);

        Task<SchemaSyncStatus> GetStatusAsync(Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<SyncSettingsResponse> UpdateSettingsAsync(
            Guid organizationId, Guid dataSourceId, UpdateSyncSettingsRequest request, CancellationToken cancellationToken = default);

        Task<List<SyncRunResponse>> ListRunsAsync(
            Guid organizationId, Guid dataSourceId, int take, CancellationToken cancellationToken = default);

        Task<DriftListResponse> GetDriftAsync(
            Guid organizationId, Guid dataSourceId, bool includeResolved, CancellationToken cancellationToken = default);

        /// <summary>A person has seen a warning. Blocking findings cannot be acknowledged: fix the source or approve a new version.</summary>
        Task<DriftFindingResponse?> AcknowledgeAsync(
            Guid organizationId, Guid findingId, Guid? userId, string? note, CancellationToken cancellationToken = default);

        /// <summary>
        /// Open blocking findings of a source, for every version. The erasure gate (Step 6, IErasureGateService)
        /// reads the same findings, keeps the ones of the approved version, and also checks the live schema.
        /// </summary>
        Task<List<DriftFindingResponse>> GetBlockingFindingsAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);
    }
}
