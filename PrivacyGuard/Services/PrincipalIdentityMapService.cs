using Microsoft.AspNetCore.DataProtection;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Services
{
    public class PrincipalIdentityMapService : IPrincipalIdentityMapService
    {
        /// <summary>Also used by ingestion, which links keys in bulk: both must encrypt the same way.</summary>
        public const string ProtectorPurpose = "Kavach.PrincipalIdentityMap.ExternalKey.v1";

        private readonly IPrincipalIdentityMapRepository _repository;
        private readonly IDataPrincipalRepository _principals;
        private readonly IDataSourceRepository _dataSources;
        private readonly IDataProtector _protector;
        private readonly IIdentityKeyHasher _hasher;

        public PrincipalIdentityMapService(
            IPrincipalIdentityMapRepository repository,
            IDataPrincipalRepository principals,
            IDataSourceRepository dataSources,
            IDataProtectionProvider dataProtectionProvider,
            IIdentityKeyHasher hasher)
        {
            _repository = repository;
            _principals = principals;
            _dataSources = dataSources;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
            _hasher = hasher;
        }

        public async Task<PrincipalIdentityMapResponse> LinkAsync(
            Guid organizationId,
            LinkPrincipalIdentityRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.ExternalKey))
                throw new ArgumentException("ExternalKey is required.");

            var principalExists = await _principals.ExistsAsync(request.DataPrincipalId, organizationId, cancellationToken);
            if (!principalExists)
                throw new KeyNotFoundException("DataPrincipal not found in your organization.");

            var ds = await _dataSources.FindActiveAsync(request.DataSourceId, organizationId, tracking: false, cancellationToken)
                ?? throw new KeyNotFoundException("DataSource not found in your organization.");

            var hmacHash = _hasher.ComputeHash(organizationId, request.DataSourceId, request.ExternalKey);

            var existingByHash = await _repository.GetByExternalKeyHashAsync(
                request.DataSourceId, organizationId, hmacHash, cancellationToken);
            if (existingByHash != null)
                throw new InvalidOperationException("This external identifier is already linked in this data source.");

            var existingForPrincipal = await _repository.GetByPrincipalAndDataSourceAsync(
                request.DataPrincipalId, request.DataSourceId, organizationId, cancellationToken);
            if (existingForPrincipal != null)
                throw new InvalidOperationException("This DataPrincipal already has an identity link for this data source.");

            var entity = new PrincipalIdentityMap
            {
                OrganizationId = organizationId,
                DataPrincipalId = request.DataPrincipalId,
                DataSourceId = request.DataSourceId,
                // Keep the key exactly as the source stores it: PostgreSQL compares text with case, so an
                // upper-cased copy would make erasure find nothing. The hash stays case-insensitive.
                EncryptedExternalKey = _protector.Protect(request.ExternalKey.Trim()),
                ExternalKeyHmacHash = hmacHash
            };

            var created = await _repository.CreateAsync(entity, cancellationToken);
            return MapToResponse(created, ds.SourceName, MaskKey(request.ExternalKey.Trim()));
        }

        public async Task<List<PrincipalIdentityMapResponse>> GetByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetByPrincipalAsync(dataPrincipalId, organizationId, cancellationToken);

            return items.Select(item =>
            {
                string masked = "***";
                try
                {
                    var plain = _protector.Unprotect(item.EncryptedExternalKey);
                    masked = MaskKey(plain);
                }
                catch
                {
                    masked = "***";
                }

                return MapToResponse(item, item.DataSource?.SourceName, masked);
            }).ToList();
        }

        public async Task<ResolvedPrincipalIdentity?> ResolveByExternalKeyAsync(
            Guid dataSourceId,
            Guid organizationId,
            string externalKey,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(externalKey))
                return null;

            var hmacHash = _hasher.ComputeHash(organizationId, dataSourceId, externalKey);

            var map = await _repository.GetByExternalKeyHashAsync(
                dataSourceId, organizationId, hmacHash, cancellationToken);

            if (map == null)
                return null;

            return new ResolvedPrincipalIdentity(
                map.Id,
                map.DataPrincipalId,
                map.DataSourceId,
                map.ExternalKeyHmacHash);
        }

        public async Task<string?> RevealExternalKeyAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetByIdAsync(id, organizationId, cancellationToken);

            if (items == null)
                return null;

            return _protector.Unprotect(items.EncryptedExternalKey);
        }

        public async Task<bool> UnlinkAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _repository.DeleteAsync(id, organizationId, cancellationToken);
        }

        public async Task<List<string>> GetExternalKeysAsync(
            Guid organizationId, Guid dataPrincipalId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            var maps = await _repository.GetByPrincipalAsync(dataPrincipalId, organizationId, cancellationToken);
            return maps
                .Where(m => m.DataSourceId == dataSourceId)
                .Select(m => _protector.Unprotect(m.EncryptedExternalKey))
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .ToList();
        }

        public async Task<(int Checked, int Updated)> RehashAllAsync(CancellationToken cancellationToken = default)
        {
            const int pageSize = 500;
            int checkedCount = 0, updatedCount = 0, skip = 0;

            while (true)
            {
                var page = await _repository.GetPageForRehashAsync(skip, pageSize, cancellationToken);
                if (page.Count == 0) break;

                foreach (var map in page)
                {
                    checkedCount++;
                    var key = _protector.Unprotect(map.EncryptedExternalKey);
                    var hash = _hasher.ComputeHash(map.OrganizationId, map.DataSourceId, key);
                    if (hash == map.ExternalKeyHmacHash) continue;

                    map.ExternalKeyHmacHash = hash;
                    updatedCount++;
                }

                await _repository.SaveChangesAsync(cancellationToken);
                _repository.ClearTracking();
                skip += page.Count;
            }

            return (checkedCount, updatedCount);
        }

        private static string MaskKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return "***";
            if (key.Length <= 2)
                return new string('*', key.Length);
            return $"{key[0]}{new string('*', key.Length - 2)}{key[^1]}";
        }

        private static PrincipalIdentityMapResponse MapToResponse(
            PrincipalIdentityMap entity,
            string? sourceName,
            string maskedKey)
        {
            return new PrincipalIdentityMapResponse(
                entity.Id,
                entity.OrganizationId,
                entity.DataPrincipalId,
                entity.DataSourceId,
                sourceName,
                entity.ExternalKeyHmacHash,
                maskedKey,
                entity.CreatedAtUtc);
        }
    }
}