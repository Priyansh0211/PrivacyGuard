using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IPrincipalIdentityMapService
    {
        Task<PrincipalIdentityMapResponse> LinkAsync(
            Guid organizationId,
            LinkPrincipalIdentityRequest request,
            CancellationToken cancellationToken = default);

        Task<List<PrincipalIdentityMapResponse>> GetByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ResolvedPrincipalIdentity?> ResolveByExternalKeyAsync(
            Guid dataSourceId,
            Guid organizationId,
            string externalKey,
            CancellationToken cancellationToken = default);

        Task<string?> RevealExternalKeyAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Recomputes every link's hash with the current secret (after the secret is set or changed).
        /// Returns how many links were checked and how many hashes changed.
        /// </summary>
        /// <summary>The principal's real (decrypted) keys in one source, for erasure and DSAR export. Never sent to a browser.</summary>
        Task<List<string>> GetExternalKeysAsync(
            Guid organizationId, Guid dataPrincipalId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<(int Checked, int Updated)> RehashAllAsync(CancellationToken cancellationToken = default);

        Task<bool> UnlinkAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}