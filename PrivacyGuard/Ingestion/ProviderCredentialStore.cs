using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Models;

namespace PrivacyGuard.Ingestion
{
    public sealed record ResolvedProvider(ProviderCredential Credential, byte[] SecretBytes);

    public interface IProviderCredentialStore
    {
        /// <summary>Creates a key + signing secret. The plain secret is returned once and never stored in clear.</summary>
        Task<(ProviderCredential Credential, string Secret)> CreateAsync(Guid organizationId, Guid? orgUnitId, string name,
            DateTime? expiresAtUtc, Guid? createdByUserId, CancellationToken cancellationToken);

        Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

        Task<bool> RevokeAsync(Guid id, Guid organizationId, CancellationToken cancellationToken);

        /// <summary>The credential for a key id when it is active, not expired and its organisation is active. Otherwise null.</summary>
        Task<ResolvedProvider?> ResolveAsync(string keyId, CancellationToken cancellationToken);

        Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken);
    }

    public sealed class ProviderCredentialStore : IProviderCredentialStore
    {
        // Own purpose string: these secrets can never be decrypted with the data-source protector, or the other way round.
        private const string ProtectorPurpose = "Kavach.Ingestion.ProviderSecrets.v1";

        private readonly ApplicationDbContext _db;
        private readonly IDataProtector _protector;

        public ProviderCredentialStore(ApplicationDbContext db, IDataProtectionProvider dataProtectionProvider)
        {
            _db = db;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        }

        public async Task<(ProviderCredential Credential, string Secret)> CreateAsync(Guid organizationId, Guid? orgUnitId, string name,
            DateTime? expiresAtUtc, Guid? createdByUserId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.");
            if (name.Trim().Length > 120) throw new ArgumentException("Name is longer than 120 characters.");
            if (expiresAtUtc.HasValue && expiresAtUtc.Value <= DateTime.UtcNow) throw new ArgumentException("The expiry date must be in the future.");
            if (orgUnitId.HasValue && !await OrgUnitExistsAsync(orgUnitId.Value, organizationId, cancellationToken))
                throw new ArgumentException("The branch does not exist in this organisation.");

            var secret = Base64Url(RandomNumberGenerator.GetBytes(32));
            var credential = new ProviderCredential
            {
                OrganizationId = organizationId,
                OrgUnitId = orgUnitId,
                Name = name.Trim(),
                KeyId = "kpk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
                EncryptedSecret = _protector.Protect(secret),
                ExpiresAtUtc = expiresAtUtc,
                CreatedByUserId = createdByUserId
            };

            _db.ProviderCredentials.Add(credential);
            await _db.SaveChangesAsync(cancellationToken);
            return (credential, secret);
        }

        public Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
            _db.ProviderCredentials.Where(c => c.OrganizationId == organizationId)
                .OrderByDescending(c => c.CreatedAtUtc).ToListAsync(cancellationToken);

        public async Task<bool> RevokeAsync(Guid id, Guid organizationId, CancellationToken cancellationToken)
        {
            var credential = await _db.ProviderCredentials
                .FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == organizationId, cancellationToken);
            if (credential == null) return false;
            if (!credential.IsActive) return true;

            credential.IsActive = false;
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task<ResolvedProvider?> ResolveAsync(string keyId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(keyId) || keyId.Length > 64) return null;

            var credential = await _db.ProviderCredentials.FirstOrDefaultAsync(c => c.KeyId == keyId, cancellationToken);
            if (credential == null || !credential.IsActive) return null;
            if (credential.ExpiresAtUtc.HasValue && credential.ExpiresAtUtc.Value <= DateTime.UtcNow) return null;

            var orgActive = await _db.Organizations.AnyAsync(o => o.OrganizationId == credential.OrganizationId && o.IsActive, cancellationToken);
            if (!orgActive) return null;

            string secret;
            try
            {
                secret = _protector.Unprotect(credential.EncryptedSecret);
            }
            catch (CryptographicException)
            {
                return null;
            }

            // Plain SQL on purpose: a normal SaveChanges would write one audit row for every webhook call.
            var now = DateTime.UtcNow;
            var id = credential.Id;
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE ProviderCredentials SET LastUsedAtUtc = {now} WHERE Id = {id}", cancellationToken);

            return new ResolvedProvider(credential, System.Text.Encoding.UTF8.GetBytes(secret));
        }

        public Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken) =>
            _db.OrgUnits.AnyAsync(o => o.Id == orgUnitId && o.OrganizationId == organizationId && o.IsActive, cancellationToken);

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
