using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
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

    /// <summary>Counters collected while a sync runs; written to its SyncRun row at the end.</summary>
    public class SyncRunTotals
    {
        public int TablesFound { get; set; }
        public int NewTables { get; set; }
        public int MissingTables { get; set; }
        public int FlaggedForReReview { get; set; }
        public bool SuggestionsRefreshed { get; set; }
        public int NewSuggestions { get; set; }
        public int? MappingVersionNumber { get; set; }
        public int NewFindings { get; set; }
        public int ResolvedFindings { get; set; }
        public int OpenBlocking { get; set; }
        public int OpenWarnings { get; set; }
    }

    /// <summary>The scheduling columns of a data source that may be due for a sync (projected by the repository).</summary>
    public record SyncCandidateRow(
        Guid Id,
        Guid OrganizationId,
        DataSourceDbType DbType,
        int? SyncIntervalHours,
        DateTime? LastSyncAttemptAtUtc,
        DateTime? LastInventoryScanAtUtc,
        int ConsecutiveSyncFailures);

    /// <summary>Severity and status of an unresolved drift finding (projected by the repository for counts).</summary>
    public record DriftFindingStateRow(DriftSeverity Severity, DriftFindingStatus Status);
}
