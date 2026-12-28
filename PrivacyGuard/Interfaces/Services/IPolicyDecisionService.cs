using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{

    public interface IPolicyDecisionService
    {
        Task<PolicyDecisionResponseDto> EvaluateAsync(
            Guid organizationId,
            PolicyDecisionRequestDto request,
            CancellationToken cancellationToken = default);
    }
}
