using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class DataSourceService : IDataSourceService
    {
        private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";

        private readonly IDataSourceRepository _repository;
        private readonly IDataProtector _protector;

        public DataSourceService(
            IDataSourceRepository repository,
            IDataProtectionProvider dataProtectionProvider)
        {
            _repository = repository;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        }

        public async Task<List<DataSourceResponse>> GetAllAsync(
            Guid organizationId,
            Guid? orgUnitId = null,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetAllByOrganizationAsync(
                organizationId, orgUnitId, cancellationToken);

            return items.Select(MapToResponse).ToList();
        }

        public async Task<DataSourceResponse?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var item = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            return item == null ? null : MapToResponse(item);
        }

        public async Task<DataSourceResponse> CreateAsync(
            Guid organizationId,
            CreateDataSourceRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.SourceName))
                throw new ArgumentException("SourceName is required.");

            var existing = await _repository.GetByNameAsync(
                request.SourceName, organizationId, cancellationToken);

            if (existing != null)
                throw new InvalidOperationException("A data source with this name already exists.");

            string? encryptedDiscovery = null;
            string? encryptedExecution = null;

            if (request.DbType == DataSourceDbType.SqlServer)
            {
                if (!string.IsNullOrWhiteSpace(request.DiscoveryConnectionString))
                {
                    ValidateSqlConnectionString(request.DiscoveryConnectionString);
                    encryptedDiscovery = _protector.Protect(request.DiscoveryConnectionString);
                }

                if (!string.IsNullOrWhiteSpace(request.ExecutionConnectionString))
                {
                    ValidateSqlConnectionString(request.ExecutionConnectionString);
                    encryptedExecution = _protector.Protect(request.ExecutionConnectionString);
                }
            }

            var entity = new DataSourceConfig
            {
                OrganizationId = organizationId,
                OrgUnitId = request.OrgUnitId,
                SourceName = request.SourceName.Trim(),
                DbType = request.DbType,
                ConnectionMode = string.IsNullOrWhiteSpace(request.ConnectionMode)
                    ? "DirectTls"
                    : request.ConnectionMode.Trim(),
                EncryptedDiscoveryConnStr = encryptedDiscovery,
                EncryptedExecutionConnStr = encryptedExecution,
                LastHealthStatus = request.DbType == DataSourceDbType.Internal
                    ? "Healthy"
                    : "PendingCheck",
                LastCheckedAtUtc = request.DbType == DataSourceDbType.Internal
                    ? DateTime.UtcNow
                    : null,
                IsActive = true
            };

            var created = await _repository.CreateAsync(entity, cancellationToken);
            return MapToResponse(created);
        }

        public async Task<DataSourceResponse?> UpdateAsync(
            Guid id,
            Guid organizationId,
            UpdateDataSourceRequest request,
            CancellationToken cancellationToken = default)
        {
            var entity = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (entity == null)
                return null;

            if (string.IsNullOrWhiteSpace(request.SourceName))
                throw new ArgumentException("SourceName is required.");

            var duplicate = await _repository.GetByNameAsync(
                request.SourceName, organizationId, cancellationToken);

            if (duplicate != null && duplicate.Id != id)
                throw new InvalidOperationException("A data source with this name already exists.");

            entity.OrgUnitId = request.OrgUnitId;
            entity.SourceName = request.SourceName.Trim();
            entity.ConnectionMode = string.IsNullOrWhiteSpace(request.ConnectionMode)
                ? entity.ConnectionMode
                : request.ConnectionMode.Trim();

            if (!string.IsNullOrWhiteSpace(request.DiscoveryConnectionString))
            {
                ValidateSqlConnectionString(request.DiscoveryConnectionString);
                entity.EncryptedDiscoveryConnStr = _protector.Protect(request.DiscoveryConnectionString);
            }

            if (!string.IsNullOrWhiteSpace(request.ExecutionConnectionString))
            {
                ValidateSqlConnectionString(request.ExecutionConnectionString);
                entity.EncryptedExecutionConnStr = _protector.Protect(request.ExecutionConnectionString);
            }

            var updated = await _repository.UpdateAsync(entity, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _repository.DeleteAsync(id, organizationId, cancellationToken);
        }

        public async Task<ConnectionHealthResult> TestConnectionAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (entity == null)
                throw new KeyNotFoundException("Data source not found.");

            var now = DateTime.UtcNow;

            if (entity.DbType == DataSourceDbType.Internal)
            {
                entity.LastHealthStatus = "Healthy";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id, true, "Healthy", "Internal Kavach data source is active.", now);
            }

            var protectedConn = entity.EncryptedDiscoveryConnStr ?? entity.EncryptedExecutionConnStr;
            if (string.IsNullOrWhiteSpace(protectedConn))
            {
                entity.LastHealthStatus = "Unconfigured";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id, false, "Unconfigured", "No connection string configured.", now);
            }

            try
            {
                var rawConnStr = _protector.Unprotect(protectedConn);
                ValidateSqlConnectionString(rawConnStr);

                await using var conn = new SqlConnection(rawConnStr);
                await conn.OpenAsync(cancellationToken);

                entity.LastHealthStatus = "Healthy";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id, true, "Healthy", "Connection succeeded over TLS.", now);
            }
            catch (Exception)
            {
                // Sanitized error: do not expose host, credentials, or internal SQL stack details
                entity.LastHealthStatus = "Unreachable";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id,
                    false,
                    "Unreachable",
                    "Unable to reach data source. Verify TLS, host, and credentials.",
                    now);
            }
        }

        private static void ValidateSqlConnectionString(string connectionString)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);

            if (string.IsNullOrWhiteSpace(builder.DataSource)
                || string.IsNullOrWhiteSpace(builder.InitialCatalog))
            {
                throw new ArgumentException("Server and Initial Catalog are required.");
            }

            if (builder.IntegratedSecurity)
                throw new ArgumentException("Integrated Security is not allowed.");

            if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
                throw new ArgumentException("AttachDbFilename is not allowed.");

            if (!builder.Encrypt)
                throw new ArgumentException("Connection string must enforce Encrypt=True.");

            var host = ExtractHost(builder.DataSource);
            if (IsPrivateOrLocalHost(host))
                throw new ArgumentException("Target host address is not permitted.");
        }

        private static string ExtractHost(string dataSource)
        {
            var withoutPrefix = dataSource.Contains(',')
                ? dataSource.Split(',')[0]
                : dataSource;

            if (withoutPrefix.Contains('\\'))
                withoutPrefix = withoutPrefix.Split('\\')[0];

            return withoutPrefix.Trim().Trim('[', ']');
        }

        private static bool IsPrivateOrLocalHost(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            if (IPAddress.TryParse(host, out var ip))
            {
                if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
                    return true;

                var bytes = ip.GetAddressBytes();
                if (ip.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
                {
                    // 10.0.0.0/8, 127.0.0.0/8, 169.254.0.0/16, 172.16.0.0/12, 192.168.0.0/16
                    if (bytes[0] == 10 || bytes[0] == 127)
                        return true;
                    if (bytes[0] == 169 && bytes[1] == 254)
                        return true;
                    if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                        return true;
                    if (bytes[0] == 192 && bytes[1] == 168)
                        return true;
                }
            }

            return false;
        }

        private static DataSourceResponse MapToResponse(DataSourceConfig item)
        {
            return new DataSourceResponse(
                item.Id,
                item.OrganizationId,
                item.OrgUnitId,
                item.SourceName,
                item.DbType,
                item.ConnectionMode,
                !string.IsNullOrWhiteSpace(item.EncryptedDiscoveryConnStr),
                !string.IsNullOrWhiteSpace(item.EncryptedExecutionConnStr),
                item.LastHealthStatus,
                item.LastCheckedAtUtc,
                item.CreatedAtUtc);
        }
    }
}