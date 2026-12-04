using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class PrincipalIdentityMapService : IPrincipalIdentityMapService
    {
        private const string ProtectorPurpose = "Kavach.PrincipalIdentityMap.ExternalKey.v1";

        private readonly IPrincipalIdentityMapRepository _repository;
        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _protector;
        private readonly byte[] _hmacKeyBytes;

        public PrincipalIdentityMapService(
            IPrincipalIdentityMapRepository repository,
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider,
            IConfiguration configuration)
        {
            _repository = repository;
            _context = context;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);

            var configuredSecret = configuration["ConnectorSecurity:IdentityHmacSecret"]
                ?? configuration["Jwt:Key"]
                ?? "Kavach-Default-Identity-Hmac-Key-Change-In-Production";

            _hmacKeyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecret));
        }

        public async Task<PrincipalIdentityMapResponse> LinkAsync(
            Guid organizationId,
            LinkPrincipalIdentityRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.ExternalKey))
                throw new ArgumentException("ExternalKey is required.");

            var principalExists = await _context.DataPrincipals
                .AsNoTracking()
                .AnyAsync(p => p.DataPrincipalId == request.DataPrincipalId && p.OrganizationId == organizationId,
                    cancellationToken);
            if (!principalExists)
                throw new KeyNotFoundException("DataPrincipal not found in your organization.");

            var ds = await _context.DataSourceConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == request.DataSourceId && d.OrganizationId == organizationId && d.IsActive,
                    cancellationToken)
                ?? throw new KeyNotFoundException("DataSource not found in your organization.");

            var normalizedKey = NormalizeExternalKey(request.ExternalKey);
            var hmacHash = ComputeHmacHash(organizationId, request.DataSourceId, normalizedKey);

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
                EncryptedExternalKey = _protector.Protect(normalizedKey),
                ExternalKeyHmacHash = hmacHash
            };

            var created = await _repository.CreateAsync(entity, cancellationToken);
            return MapToResponse(created, ds.SourceName, MaskKey(normalizedKey));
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

            var normalizedKey = NormalizeExternalKey(externalKey);
            var hmacHash = ComputeHmacHash(organizationId, dataSourceId, normalizedKey);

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
            var items = await _context.PrincipalIdentityMaps
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id && p.OrganizationId == organizationId, cancellationToken);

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

        private static string NormalizeExternalKey(string key) =>
            key.Trim().ToUpperInvariant();

        private string ComputeHmacHash(Guid organizationId, Guid dataSourceId, string normalizedKey)
        {
            var payload = $"{organizationId:D}:{dataSourceId:D}:{normalizedKey}";
            using var hmac = new HMACSHA256(_hmacKeyBytes);
            var hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return Convert.ToHexString(hashBytes).ToLowerInvariant();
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