using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IVendorGovernanceService
    {
        // 1. Vendor Registry & Lifecycle
        Task<(List<VendorSummaryDto> Items, int TotalCount)> GetVendorsAsync(
            Guid organizationId,
            string? search,
            string? lifecycleStatus,
            string? riskLevel,
            int page = 1,
            int pageSize = 20,
            CancellationToken ct = default);

        Task<VendorDetailDto?> GetVendorByIdAsync(
            Guid organizationId,
            Guid vendorId,
            CancellationToken ct = default);

        Task<VendorDetailDto> CreateVendorRequestAsync(
            Guid organizationId,
            Guid actorUserId,
            CreateVendorRequestDto dto,
            CancellationToken ct = default);

        Task<VendorDetailDto?> UpdateVendorRegistryAsync(
            Guid organizationId,
            Guid vendorId,
            UpdateVendorRegistryDto dto,
            CancellationToken ct = default);

        Task<(bool Success, string Message, VendorDetailDto? Vendor)> TransitionLifecycleAsync(
            Guid organizationId,
            Guid vendorId,
            Guid actorUserId,
            TransitionVendorLifecycleDto dto,
            CancellationToken ct = default);

        // 2. Vendor Risk Assessment (Weighted Score + Maker-Checker)
        Task<RiskAssessmentResponseDto> SubmitRiskAssessmentAsync(
            Guid organizationId,
            Guid vendorId,
            Guid submitterUserId,
            SubmitVendorRiskAssessmentDto dto,
            CancellationToken ct = default);

        Task<(bool Success, string Message, RiskAssessmentResponseDto? Assessment)> ReviewRiskAssessmentAsync(
            Guid organizationId,
            Guid vendorId,
            Guid assessmentId,
            Guid reviewerUserId,
            ReviewRiskAssessmentDto dto,
            CancellationToken ct = default);

        // 3. Sub-Processor Management
        Task<SubProcessorResponseDto> AddSubProcessorAsync(
            Guid organizationId,
            Guid parentVendorId,
            CreateSubProcessorDto dto,
            CancellationToken ct = default);

        Task<(bool Success, string Message, SubProcessorResponseDto? SubProcessor)> ReviewSubProcessorAsync(
            Guid organizationId,
            Guid parentVendorId,
            Guid subProcessorId,
            Guid reviewerUserId,
            ReviewSubProcessorDto dto,
            CancellationToken ct = default);

        // 4. Contract & DPA Management
        Task<VendorContractResponseDto> AddContractAsync(
            Guid organizationId,
            Guid vendorId,
            CreateVendorContractDto dto,
            CancellationToken ct = default);

        Task<int> ProcessContractRenewalAlertsAsync(CancellationToken ct = default);

        // 5. Periodic Reviews & Issue Tracking
        Task<VendorReviewResponseDto> ScheduleReviewAsync(
            Guid organizationId,
            Guid vendorId,
            ScheduleVendorReviewDto dto,
            CancellationToken ct = default);

        Task<(bool Success, string Message, VendorReviewResponseDto? Review)> CompleteReviewAsync(
            Guid organizationId,
            Guid vendorId,
            Guid reviewId,
            Guid reviewerUserId,
            CompleteVendorReviewDto dto,
            CancellationToken ct = default);

        // 6. Offboarding & Data Deletion Proof
        Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> InitiateOffboardingAsync(
            Guid organizationId,
            Guid vendorId,
            Guid initiatedByUserId,
            InitiateVendorOffboardingDto dto,
            CancellationToken ct = default);

        Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> CompleteOffboardingAsync(
            Guid organizationId,
            Guid vendorId,
            Guid offboardingId,
            Guid verifiedByUserId,
            CompleteVendorOffboardingDto dto,
            CancellationToken ct = default);

        Task<(int ContractAlerts, int OverdueReviewAlerts)> RunScheduledGovernanceChecksAsync(CancellationToken ct = default);

        Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> CompleteOffboardingWithFileAsync(
            Guid organizationId, Guid vendorId, Guid offboardingId, Guid verifiedByUserId,
            bool apiKeysAndWebhooksRevoked, bool systemAccessClosed, Stream? certificateStream,
            string? certificateFileName, string? closureNotes, CancellationToken ct = default);
    }
}