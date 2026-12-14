using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>Another sync of the same data source holds the lease (worker or a person). Maps to HTTP 409.</summary>
    public class SyncAlreadyRunningException : InvalidOperationException
    {
        public SyncAlreadyRunningException()
            : base("A sync of this data source is already running. Try again in a few minutes.") { }
    }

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
        /// Open blocking findings of a source. Step 6 (erasure executors) calls this before running on the
        /// approved version and stops when the list is not empty.
        /// </summary>
        Task<List<DriftFindingResponse>> GetBlockingFindingsAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);
    }

    public record DueSyncSource(Guid OrganizationId, Guid DataSourceId, DateTime DueAtUtc);

    public record UpdateSyncSettingsRequest(bool SyncEnabled, int? SyncIntervalHours);

    public record AcknowledgeDriftRequest(string? Note);

    public record SyncSettingsResponse(
        bool SyncEnabled,
        int IntervalHours,
        /// <summary>True when the source has no interval of its own and uses the server default.</summary>
        bool UsesDefaultInterval,
        DateTime? LastSyncAttemptAtUtc,
        string LastSyncStatus,
        int ConsecutiveFailures,
        /// <summary>Null when sync is paused or the source has not been scanned once by a person yet.</summary>
        DateTime? NextSyncDueAtUtc);

    public record SyncRunResponse(
        Guid Id,
        Guid DataSourceId,
        SyncTrigger Trigger,
        Guid? TriggeredByUserId,
        SyncRunStatus Status,
        DateTime StartedAtUtc,
        DateTime? CompletedAtUtc,
        int TablesFound,
        int NewTables,
        int MissingTables,
        int FlaggedForReReview,
        bool SuggestionsRefreshed,
        int NewSuggestions,
        int? MappingVersionNumber,
        int NewFindings,
        int ResolvedFindings,
        int OpenBlocking,
        int OpenWarnings,
        string? ErrorMessage);

    public record SchemaSyncResult(
        SyncRunResponse Run,
        SchemaSyncStatus Status);

    public record SchemaSyncStatus(
        Guid DataSourceId,
        SyncSettingsResponse Settings,
        SyncRunResponse? LastRun,
        int? ApprovedVersionNumber,
        int OpenBlocking,
        int OpenWarnings,
        /// <summary>True while open blocking findings exist: erasure on the approved version would fail or miss data.</summary>
        bool ErasureBlocked);

    public record DriftFindingResponse(
        Guid Id,
        Guid DataSourceId,
        Guid MappingVersionId,
        int MappingVersionNumber,
        DriftKind Kind,
        DriftSeverity Severity,
        string SchemaName,
        string TableName,
        string? ColumnName,
        string Detail,
        DriftFindingStatus Status,
        bool IsBlocking,
        DateTime FirstDetectedAtUtc,
        DateTime LastSeenAtUtc,
        DateTime? ResolvedAtUtc,
        Guid? AcknowledgedByUserId,
        DateTime? AcknowledgedAtUtc,
        string? AcknowledgeNote);

    public record DriftListResponse(
        int OpenBlocking,
        int OpenWarnings,
        List<DriftFindingResponse> Items);
}
