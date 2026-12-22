using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IProviderCredentialRepository
    {
        Task AddAsync(ProviderCredential credential, CancellationToken cancellationToken);
        /// <summary>All keys of the organisation, with their data source.</summary>
        Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken);
        Task<List<ProviderCredential>> ListByDataSourceAsync(Guid dataSourceId, Guid organizationId, CancellationToken cancellationToken);
        Task<ProviderCredential?> GetByIdAsync(Guid id, Guid organizationId, CancellationToken cancellationToken);
        /// <summary>The key with its data source (to check the source is still an active ApiBridge source).</summary>
        Task<ProviderCredential?> GetByKeyIdAsync(string keyId, CancellationToken cancellationToken);
        Task SaveChangesAsync(CancellationToken cancellationToken);
        Task<bool> IsOrganizationActiveAsync(Guid organizationId, CancellationToken cancellationToken);
        Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken);

        /// <summary>Sets LastUsedAtUtc without an audit row (it changes on every webhook call).</summary>
        Task TouchLastUsedAsync(Guid id, DateTime usedAtUtc, CancellationToken cancellationToken);
    }
}
