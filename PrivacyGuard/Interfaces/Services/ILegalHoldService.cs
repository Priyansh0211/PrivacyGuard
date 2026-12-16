using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ILegalHoldService
    {
        Task<LegalHoldResponse> PlaceHoldAsync(
            Guid organizationId,
            Guid? placedByUserId,
            PlaceLegalHoldRequest request,
            CancellationToken cancellationToken = default);

        Task<LegalHoldResponse?> ReleaseHoldAsync(
            Guid id,
            Guid organizationId,
            Guid? releasedByUserId,
            CancellationToken cancellationToken = default);

        Task<List<LegalHoldResponse>> GetActiveByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<List<LegalHoldResponse>> GetAllByOrganizationAsync(
            Guid organizationId,
            bool activeOnly = true,
            CancellationToken cancellationToken = default);

        Task<bool> IsPrincipalOnHoldAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            Guid? dataSourceId = null,
            CancellationToken cancellationToken = default);
    }
}