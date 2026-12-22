using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public sealed class ProviderCredentialService : IProviderCredentialService
    {
        // Own purpose string: these secrets can never be decrypted with the data-source protector, or the other way round.
        private const string ProtectorPurpose = "Kavach.Ingestion.ProviderSecrets.v1";

        private readonly IProviderCredentialRepository _credentials;
        private readonly IDataSourceRepository _dataSources;
        private readonly IDataProtector _protector;

        public ProviderCredentialService(IProviderCredentialRepository credentials, IDataSourceRepository dataSources,
            IDataProtectionProvider dataProtectionProvider)
        {
            _credentials = credentials;
            _dataSources = dataSources;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        }

        public async Task<(ProviderCredential Credential, string Secret)> CreateAsync(Guid organizationId, Guid dataSourceId, Guid? orgUnitId,
            string name, DateTime? expiresAtUtc, Guid? createdByUserId, CancellationToken cancellationToken)
        {
            var source = dataSourceId == Guid.Empty ? null : await _dataSources.GetByIdAsync(dataSourceId, organizationId, cancellationToken);
            if (source == null || !source.IsActive) throw new ArgumentException("Choose an active data source.");
            if (source.ConnectionMode != ConnectorModes.ApiBridge)
                throw new ArgumentException("Webhook keys are only for API Bridge data sources. A Direct DB source is read by Kavach itself.");
            orgUnitId ??= source.OrgUnitId;

            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.");
            if (name.Trim().Length > 120) throw new ArgumentException("Name is longer than 120 characters.");
            if (expiresAtUtc.HasValue && expiresAtUtc.Value <= DateTime.UtcNow) throw new ArgumentException("The expiry date must be in the future.");
            if (orgUnitId.HasValue && !await OrgUnitExistsAsync(orgUnitId.Value, organizationId, cancellationToken))
                throw new ArgumentException("The branch does not exist in this organisation.");

            var secret = Base64Url(RandomNumberGenerator.GetBytes(32));
            var credential = new ProviderCredential
            {
                OrganizationId = organizationId,
                DataSourceId = source.Id,
                OrgUnitId = orgUnitId,
                Name = name.Trim(),
                KeyId = "kpk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
                EncryptedSecret = _protector.Protect(secret),
                ExpiresAtUtc = expiresAtUtc,
                CreatedByUserId = createdByUserId
            };

            await _credentials.AddAsync(credential, cancellationToken);
            return (credential, secret);
        }

        public Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
            _credentials.ListAsync(organizationId, cancellationToken);

        public async Task<bool> RevokeAsync(Guid id, Guid organizationId, CancellationToken cancellationToken)
        {
            var credential = await _credentials.GetByIdAsync(id, organizationId, cancellationToken);
            if (credential == null) return false;
            if (!credential.IsActive) return true;

            credential.IsActive = false;
            await _credentials.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task<ResolvedProvider?> ResolveAsync(string keyId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(keyId) || keyId.Length > 64) return null;

            var credential = await _credentials.GetByKeyIdAsync(keyId, cancellationToken);
            if (credential == null || !credential.IsActive) return null;
            if (credential.ExpiresAtUtc.HasValue && credential.ExpiresAtUtc.Value <= DateTime.UtcNow) return null;

            var orgActive = await _credentials.IsOrganizationActiveAsync(credential.OrganizationId, cancellationToken);
            if (!orgActive) return null;
            // The source was switched off (or is no longer an API Bridge source): its key stops working too.
            if (credential.DataSource == null || !credential.DataSource.IsActive
                || credential.DataSource.ConnectionMode != ConnectorModes.ApiBridge) return null;

            string secret;
            try
            {
                secret = _protector.Unprotect(credential.EncryptedSecret);
            }
            catch (CryptographicException)
            {
                return null;
            }

            await _credentials.TouchLastUsedAsync(credential.Id, DateTime.UtcNow, cancellationToken);

            return new ResolvedProvider(credential, System.Text.Encoding.UTF8.GetBytes(secret));
        }

        public Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken) =>
            _credentials.OrgUnitExistsAsync(orgUnitId, organizationId, cancellationToken);

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
