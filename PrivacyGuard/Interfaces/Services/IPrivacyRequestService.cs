using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IPrivacyRequestService
    {
        // User jab nayi request raise karega
        Task<PrivacyRequest> RaiseRequestAsync(CreatePrivacyRequestDto requestDto, Guid organizationId);

        // Admin/DPO jab request resolve karega
        Task<bool> ResolveRequestAsync(Guid requestId, ResolvePrivacyRequestDto resolveDto, Guid organizationId);

        // User apni requests ki history dekhega
        Task<IEnumerable<PrivacyRequest>> GetMyRequestsAsync(string dataPrincipalId, Guid organizationId);
        Task<PrivacyRequestListResponseDto> GetFilteredRequestsAsync(
        Guid organizationId, string? search, string? status, string? type, bool overdueOnly, int page, int pageSize, BranchScope scope);

        Task<PrivacyRequestDetailDto?> GetRequestDetailsAsync(Guid requestId, Guid organizationId);

        // Starts the Kavach job (dry run) that carries out this request; the request closes when the job completes.
        Task<ComplianceJobResponse> StartComplianceJobAsync(
            Guid requestId, Guid organizationId, Guid? userId, IReadOnlyList<Guid>? targetDataSourceIds,
            CancellationToken cancellationToken = default);
    }
}