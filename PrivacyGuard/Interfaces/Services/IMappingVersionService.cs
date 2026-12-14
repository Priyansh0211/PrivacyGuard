using PrivacyGuard.Models;
using PrivacyGuard.Services.Inventory;

namespace PrivacyGuard.Interfaces.Services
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

    /// <summary>What an erasure step runs on: the approved snapshot, already turned into mapping objects.</summary>
    public record ApprovedMappingSet(Guid VersionId, int VersionNumber, List<SchemaFieldMapping> Mappings);

    public interface IMappingVersionService
    {
        /// <summary>True when erasure for this source must run on a DPO-approved version.</summary>
        bool IsApprovalRequired(DataSourceDbType dbType);

        Task<MappingApprovalStatus> GetStatusAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<List<MappingVersionSummary>> ListAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<MappingVersionDetail?> GetAsync(
            Guid organizationId, Guid versionId, CancellationToken cancellationToken = default);

        /// <summary>Freezes the live mappings as a new version and sends it to the DPO.</summary>
        Task<SubmitMappingVersionResult> SubmitAsync(
            Guid organizationId, Guid dataSourceId, Guid userId, string? note, CancellationToken cancellationToken = default);

        Task<MappingVersionSummary?> WithdrawAsync(
            Guid organizationId, Guid versionId, Guid userId, CancellationToken cancellationToken = default);

        Task<MappingVersionSummary?> ApproveAsync(
            Guid organizationId, Guid versionId, Guid approverUserId, string? note, CancellationToken cancellationToken = default);

        Task<MappingVersionSummary?> RejectAsync(
            Guid organizationId, Guid versionId, Guid approverUserId, string? reason, CancellationToken cancellationToken = default);

        /// <summary>The approved snapshot for a source, or null if none. Checks the stored hash before returning it.</summary>
        Task<ApprovedMappingSet?> GetApprovedMappingsAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);
    }
}
