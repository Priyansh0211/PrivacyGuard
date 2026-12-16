using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    public record SubmitMappingVersionRequest(string? Note);

    public record ApproveMappingVersionRequest(string? Note);

    public record RejectMappingVersionRequest(string? Reason);

    public record MappingVersionSummary(
        Guid Id,
        Guid DataSourceId,
        int VersionNumber,
        MappingVersionStatus Status,
        int MappingCount,
        int TableCount,
        int ExemptCount,
        int SensitiveCount,
        string SnapshotHash,
        Guid SubmittedByUserId,
        DateTime SubmittedAtUtc,
        string? SubmitNote,
        Guid? DecidedByUserId,
        DateTime? DecidedAtUtc,
        string? DecisionNote);

    public record MappingVersionDetail(
        MappingVersionSummary Version,
        MappingChangeSummary Changes,
        List<string> Warnings,
        /// <summary>The live mappings were edited after this version was submitted (the snapshot itself never changes).</summary>
        bool LiveChangedSinceSubmit,
        MappingSnapshot Snapshot);

    public record MappingApprovalStatus(
        Guid DataSourceId,
        /// <summary>False for the built-in source, or when MappingApproval:Enforce is off.</summary>
        bool ApprovalRequired,
        MappingVersionSummary? Approved,
        MappingVersionSummary? Pending,
        /// <summary>Live mappings differ from the approved version: submit a new version for the DPO.</summary>
        bool HasUnsubmittedChanges,
        int LiveMappingCount);

    public record SubmitMappingVersionResult(
        bool Submitted,
        MappingVersionSummary? Version,
        List<string> Errors,
        List<string> Warnings);

    /// <summary>One row of the approver's inbox: a version that waits for a decision, across all data sources.</summary>
    public record PendingMappingVersionItem(
        MappingVersionSummary Version,
        string DataSourceName,
        DataSourceDbType DbType,
        string? SubmittedByName,
        /// <summary>False when the caller submitted this version and self-approval is off: the button should be disabled.</summary>
        bool CanApprove);

    /// <summary>What an erasure step runs on: the approved snapshot, already turned into mapping objects.</summary>
    public record ApprovedMappingSet(Guid VersionId, int VersionNumber, List<SchemaFieldMapping> Mappings);
}
