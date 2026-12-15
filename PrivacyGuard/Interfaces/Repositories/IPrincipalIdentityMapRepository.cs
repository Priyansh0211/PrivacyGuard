using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IPrincipalIdentityMapRepository
    {
        Task<List<PrincipalIdentityMap>> GetByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<List<PrincipalIdentityMap>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<PrincipalIdentityMap?> GetByExternalKeyHashAsync(
            Guid dataSourceId,
            Guid organizationId,
            string externalKeyHmacHash,
            CancellationToken cancellationToken = default);

        Task<PrincipalIdentityMap?> GetByPrincipalAndDataSourceAsync(
            Guid dataPrincipalId,
            Guid dataSourceId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<PrincipalIdentityMap> CreateAsync(
            PrincipalIdentityMap entity,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<PrincipalIdentityMap?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        /// <summary>One page of all links (every organization), tracked, ordered by Id. For the one-time rehash.</summary>
        Task<List<PrincipalIdentityMap>> GetPageForRehashAsync(
            int skip,
            int take,
            CancellationToken cancellationToken = default);

        Task SaveChangesAsync(CancellationToken cancellationToken = default);

        void ClearTracking();
    }
}