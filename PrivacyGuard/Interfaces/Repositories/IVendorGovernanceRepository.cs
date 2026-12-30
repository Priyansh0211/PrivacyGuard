using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IVendorGovernanceRepository
    {
        Task<(List<DataProcessor> Items, int TotalCount)> GetVendorsAsync(
            Guid organizationId, string? search, string? lifecycleStatus, string? riskLevel,
            int page, int pageSize, CancellationToken ct = default);

        Task<DataProcessor?> GetVendorWithDetailsAsync(Guid organizationId, Guid vendorId, CancellationToken ct = default);
        Task<DataProcessor?> GetVendorForUpdateAsync(Guid organizationId, Guid vendorId, bool includeRelations = false, CancellationToken ct = default);
        Task<bool> VendorCodeExistsAsync(Guid organizationId, string normalizedCode, CancellationToken ct = default);
        Task AddVendorAsync(DataProcessor vendor, CancellationToken ct = default);

        // Risk Assessments
        Task AddRiskAssessmentAsync(VendorRiskAssessment assessment, CancellationToken ct = default);
        Task<VendorRiskAssessment?> GetRiskAssessmentAsync(Guid organizationId, Guid vendorId, Guid assessmentId, CancellationToken ct = default);

        // Sub-Processors
        Task AddSubProcessorAsync(SubProcessor subProcessor, CancellationToken ct = default);
        Task<SubProcessor?> GetSubProcessorAsync(Guid organizationId, Guid parentVendorId, Guid subProcessorId, CancellationToken ct = default);

        // Contracts & Alerts
        Task AddContractAsync(VendorContract contract, CancellationToken ct = default);
        Task<List<VendorContract>> GetActiveOrExpiringContractsAsync(CancellationToken ct = default);
        Task<List<VendorContract>> GetVendorActiveContractsAsync(Guid organizationId, Guid vendorId, CancellationToken ct = default);
        void AddNotification(Notification notification);

        // Periodic Reviews
        Task AddReviewAsync(VendorReview review, CancellationToken ct = default);
        Task<VendorReview?> GetReviewAsync(Guid organizationId, Guid vendorId, Guid reviewId, CancellationToken ct = default);

        // Offboarding
        Task AddOffboardingAsync(VendorOffboarding offboarding, CancellationToken ct = default);
        Task<VendorOffboarding?> GetOffboardingAsync(Guid organizationId, Guid vendorId, Guid offboardingId, CancellationToken ct = default);

        Task SaveChangesAsync(CancellationToken ct = default);

        Task<bool> UserBelongsToOrgAsync(Guid organizationId, Guid userId, CancellationToken ct = default);
        Task<List<Guid>> FilterValidSystemIdsAsync(Guid organizationId, IEnumerable<Guid> systemIds, CancellationToken ct = default);
        Task<List<VendorReview>> GetOverdueScheduledReviewsAsync(DateTime utcNow, CancellationToken ct = default);
        Task<int> RevokeVendorConnectedCredentialsAsync(Guid organizationId, IEnumerable<Guid> connectedSystemIds, CancellationToken ct = default);
    }
}