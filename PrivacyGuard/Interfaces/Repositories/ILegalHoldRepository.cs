using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface ILegalHoldRepository
    {
        Task<List<LegalHoldRecord>> GetActiveByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<List<LegalHoldRecord>> GetAllByOrganizationAsync(
            Guid organizationId,
            bool activeOnly = true,
            CancellationToken cancellationToken = default);

        Task<LegalHoldRecord?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<bool> HasActiveHoldAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            Guid? dataSourceId = null,
            CancellationToken cancellationToken = default);

        Task<LegalHoldRecord> CreateAsync(
            LegalHoldRecord entity,
            CancellationToken cancellationToken = default);

        Task<LegalHoldRecord> UpdateAsync(
            LegalHoldRecord entity,
            CancellationToken cancellationToken = default);
    }
}