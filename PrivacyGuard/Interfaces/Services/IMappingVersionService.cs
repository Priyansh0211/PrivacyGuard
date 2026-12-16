using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IMappingVersionService
    {
        /// <summary>True when erasure for this source must run on a DPO-approved version.</summary>
        bool IsApprovalRequired(DataSourceDbType dbType);

        Task<MappingApprovalStatus> GetStatusAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<List<MappingVersionSummary>> ListAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        /// <summary>All versions waiting for a decision in the organization (the approver's inbox).</summary>
        Task<List<PendingMappingVersionItem>> ListPendingAsync(
            Guid organizationId, Guid currentUserId, CancellationToken cancellationToken = default);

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
