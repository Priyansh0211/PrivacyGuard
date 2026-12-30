using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IDataSharingRepository
    {
        Task<(List<DataSharingRequest> Items, int TotalCount)> GetRequestsAsync(
            Guid organizationId, string? sharingType, string? status, string? search,
            int page, int pageSize, CancellationToken ct = default);

        Task<DataSharingRequest?> GetRequestWithDetailsAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default);

        Task<DataSharingRequest?> GetRequestForUpdateAsync(
            Guid organizationId, Guid requestId, bool includeApprovals = false, CancellationToken ct = default);

        Task<DataProcessor?> GetDataProcessorAsync(
            Guid organizationId, Guid processorId, CancellationToken ct = default);

        Task<ConsentPurpose?> GetConsentPurposeAsync(
            Guid organizationId, Guid purposeId, CancellationToken ct = default);

        Task AddRequestAsync(DataSharingRequest request, CancellationToken ct = default);
        Task AddApprovalsAsync(IEnumerable<SharingApproval> approvals, CancellationToken ct = default);

        Task AddDisclosureAsync(DisclosureRecord disclosure, CancellationToken ct = default);
        Task AddEvidenceAsync(DisclosureEvidence evidence, CancellationToken ct = default);

        Task<DisclosureRecord?> GetDisclosureWithEvidenceForUpdateAsync(
            Guid organizationId, Guid disclosureId, CancellationToken ct = default);

        Task<(List<DisclosureRecord> Items, int TotalCount)> GetSharingRegisterAsync(
            Guid organizationId, string? sharingType, string? search,
            int page, int pageSize, CancellationToken ct = default);

        Task SaveChangesAsync(CancellationToken ct = default);
    }
}