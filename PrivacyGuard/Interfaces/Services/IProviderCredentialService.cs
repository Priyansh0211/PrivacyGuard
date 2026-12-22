using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>Webhook provider keys and their signing secrets (encrypted with Data Protection).</summary>
    public interface IProviderCredentialService
    {
        /// <summary>Creates a key + signing secret. The plain secret is returned once and never stored in clear.</summary>
        /// <summary>
        /// The key belongs to one active ApiBridge data source. orgUnitId null = the source's branch.
        /// Throws ArgumentException (safe to show) when the source cannot take a key.
        /// </summary>
        Task<(ProviderCredential Credential, string Secret)> CreateAsync(Guid organizationId, Guid dataSourceId, Guid? orgUnitId,
            string name, DateTime? expiresAtUtc, Guid? createdByUserId, CancellationToken cancellationToken);

        Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

        Task<bool> RevokeAsync(Guid id, Guid organizationId, CancellationToken cancellationToken);

        /// <summary>The credential for a key id when it is active, not expired and its organisation is active. Otherwise null.</summary>
        Task<ResolvedProvider?> ResolveAsync(string keyId, CancellationToken cancellationToken);

        Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken);
    }
}
