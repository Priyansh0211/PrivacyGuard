using System.Data;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class SchemaFieldMappingService : ISchemaFieldMappingService
    {
        private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";
        private static readonly Regex IdentifierPattern = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        private readonly ISchemaFieldMappingRepository _repository;
        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _protector;

        public SchemaFieldMappingService(
            ISchemaFieldMappingRepository repository,
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider)
        {
            _repository = repository;
            _context = context;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        }

        public async Task<List<DiscoveredColumnDto>> DiscoverColumnsAsync(
            Guid dataSourceId,
            Guid organizationId,
            string? schemaFilter = null,
            string? tableFilter = null,
            CancellationToken cancellationToken = default)
        {
            var ds = await _context.DataSourceConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == dataSourceId && d.OrganizationId == organizationId && d.IsActive,
                    cancellationToken)
                ?? throw new KeyNotFoundException("Data source not found.");

            var existingMappings = await _repository.GetByDataSourceAsync(
                dataSourceId, organizationId, includeInactive: true, cancellationToken);

            var mappingLookup = existingMappings.ToDictionary(
                m => $"{m.SchemaName}.{m.TableName}.{m.ColumnName}".ToLowerInvariant(),
                m => m.Id);

            if (ds.DbType == DataSourceDbType.Internal)
            {
                return DiscoverInternalDataPrincipalColumns(mappingLookup, schemaFilter, tableFilter);
            }

            var protectedConn = ds.EncryptedDiscoveryConnStr ?? ds.EncryptedExecutionConnStr;
            if (string.IsNullOrWhiteSpace(protectedConn))
                throw new InvalidOperationException("No discovery connection string configured for this data source.");

            var connStr = _protector.Unprotect(protectedConn);
            ValidateSqlConnectionString(connStr);

            var results = new List<DiscoveredColumnDto>();

            try
            {
                await using var conn = new SqlConnection(connStr);
                await conn.OpenAsync(cancellationToken);

                const string sql = @"
                    SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE (@SchemaFilter IS NULL OR TABLE_SCHEMA = @SchemaFilter)
                      AND (@TableFilter IS NULL OR TABLE_NAME LIKE '%' + @TableFilter + '%')
                    ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION;";

                await using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.Add("@SchemaFilter", SqlDbType.NVarChar, 128).Value =
                    string.IsNullOrWhiteSpace(schemaFilter) ? DBNull.Value : schemaFilter.Trim();
                cmd.Parameters.Add("@TableFilter", SqlDbType.NVarChar, 128).Value =
                    string.IsNullOrWhiteSpace(tableFilter) ? DBNull.Value : tableFilter.Trim();

                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    var schemaName = reader.GetString(0);
                    var tableName = reader.GetString(1);
                    var columnName = reader.GetString(2);
                    var dataType = reader.GetString(3);
                    var isNullable = string.Equals(reader.GetString(4), "YES", StringComparison.OrdinalIgnoreCase);

                    var key = $"{schemaName}.{tableName}.{columnName}".ToLowerInvariant();
                    var alreadyMapped = mappingLookup.TryGetValue(key, out var mappingId);

                    results.Add(new DiscoveredColumnDto(
                        schemaName,
                        tableName,
                        columnName,
                        dataType,
                        isNullable,
                        alreadyMapped,
                        alreadyMapped ? mappingId : null));
                }
            }
            catch (SqlException)
            {
                throw new InvalidOperationException("Unable to read schema metadata from target SQL Server.");
            }

            return results;
        }

        public async Task<List<SchemaFieldMappingResponse>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            bool includeInactive = false,
            CancellationToken cancellationToken = default)
        {
            var list = await _repository.GetByDataSourceAsync(
                dataSourceId, organizationId, includeInactive, cancellationToken);
            return list.Select(MapToResponse).ToList();
        }

        public async Task<List<SchemaFieldMappingResponse>> GetByDataInventoryAsync(
            Guid dataInventoryId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var list = await _repository.GetByDataInventoryAsync(
                dataInventoryId, organizationId, cancellationToken);
            return list.Select(MapToResponse).ToList();
        }

        public async Task<SchemaFieldMappingResponse?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var item = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            return item == null ? null : MapToResponse(item);
        }

        public async Task<SchemaFieldMappingResponse> CreateAsync(
            Guid organizationId,
            CreateSchemaFieldMappingRequest request,
            CancellationToken cancellationToken = default)
        {
            await ValidateReferencesAndInputsAsync(
                organizationId,
                request.DataSourceId,
                request.DataInventoryId,
                request.SchemaName,
                request.TableName,
                request.ColumnName,
                request.LookupKeyColumn,
                request.ActionOnErase,
                request.MaskStrategy,
                request.IsExemptFromErasure,
                request.StatutoryRetentionBasis,
                cancellationToken);

            var duplicate = await _repository.ExistsColumnMappingAsync(
                request.DataSourceId, request.SchemaName, request.TableName, request.ColumnName, null, cancellationToken);
            if (duplicate)
                throw new InvalidOperationException("This column is already mapped for the selected data source.");

            var entity = new SchemaFieldMapping
            {
                OrganizationId = organizationId,
                DataSourceId = request.DataSourceId,
                DataInventoryId = request.DataInventoryId,
                SchemaName = request.SchemaName.Trim(),
                TableName = request.TableName.Trim(),
                ColumnName = request.ColumnName.Trim(),
                DataType = string.IsNullOrWhiteSpace(request.DataType) ? "nvarchar" : request.DataType.Trim(),
                LookupKeyColumn = request.LookupKeyColumn.Trim(),
                ActionOnErase = request.ActionOnErase,
                MaskStrategy = request.MaskStrategy,
                StatutoryRetentionBasis = string.IsNullOrWhiteSpace(request.StatutoryRetentionBasis)
                    ? null
                    : request.StatutoryRetentionBasis.Trim(),
                IsExemptFromErasure = request.IsExemptFromErasure,
                IsActive = true
            };

            var created = await _repository.CreateAsync(entity, cancellationToken);
            return MapToResponse(created);
        }

        public async Task<SchemaFieldMappingResponse?> UpdateAsync(
            Guid id,
            Guid organizationId,
            UpdateSchemaFieldMappingRequest request,
            CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (existing == null)
                return null;

            await ValidateReferencesAndInputsAsync(
                organizationId,
                existing.DataSourceId,
                request.DataInventoryId,
                request.SchemaName,
                request.TableName,
                request.ColumnName,
                request.LookupKeyColumn,
                request.ActionOnErase,
                request.MaskStrategy,
                request.IsExemptFromErasure,
                request.StatutoryRetentionBasis,
                cancellationToken);

            var duplicate = await _repository.ExistsColumnMappingAsync(
                existing.DataSourceId, request.SchemaName, request.TableName, request.ColumnName, id, cancellationToken);
            if (duplicate)
                throw new InvalidOperationException("Another mapping already exists for this column.");

            existing.DataInventoryId = request.DataInventoryId;
            existing.SchemaName = request.SchemaName.Trim();
            existing.TableName = request.TableName.Trim();
            existing.ColumnName = request.ColumnName.Trim();
            existing.DataType = string.IsNullOrWhiteSpace(request.DataType) ? existing.DataType : request.DataType.Trim();
            existing.LookupKeyColumn = request.LookupKeyColumn.Trim();
            existing.ActionOnErase = request.ActionOnErase;
            existing.MaskStrategy = request.MaskStrategy;
            existing.StatutoryRetentionBasis = string.IsNullOrWhiteSpace(request.StatutoryRetentionBasis)
                ? null
                : request.StatutoryRetentionBasis.Trim();
            existing.IsExemptFromErasure = request.IsExemptFromErasure;
            existing.IsActive = request.IsActive;

            var updated = await _repository.UpdateAsync(existing, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<bool> DeactivateAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _repository.DeactivateAsync(id, organizationId, cancellationToken);
        }

        private async Task ValidateReferencesAndInputsAsync(
            Guid organizationId,
            Guid dataSourceId,
            Guid? dataInventoryId,
            string schemaName,
            string tableName,
            string columnName,
            string lookupKeyColumn,
            ErasureActionType actionOnErase,
            MaskStrategyType maskStrategy,
            bool isExemptFromErasure,
            string? statutoryRetentionBasis,
            CancellationToken cancellationToken)
        {
            var dsExists = await _context.DataSourceConfigs
                .AnyAsync(d => d.Id == dataSourceId && d.OrganizationId == organizationId && d.IsActive,
                    cancellationToken);
            if (!dsExists)
                throw new KeyNotFoundException("Target data source not found in your organization.");

            if (dataInventoryId.HasValue)
            {
                var invExists = await _context.DataInventories
                    .AnyAsync(i => i.DataInventoryId == dataInventoryId.Value && i.OrganizationId == organizationId,
                        cancellationToken);
                if (!invExists)
                    throw new KeyNotFoundException("Referenced DataInventory item not found in your organization.");
            }

            ValidateIdentifier(schemaName, nameof(schemaName));
            ValidateIdentifier(tableName, nameof(tableName));
            ValidateIdentifier(columnName, nameof(columnName));
            ValidateIdentifier(lookupKeyColumn, nameof(lookupKeyColumn));

            if (actionOnErase == ErasureActionType.Mask && maskStrategy == MaskStrategyType.None)
                throw new ArgumentException("MaskStrategy must be specified when ActionOnErase is Mask.");

            if (isExemptFromErasure && string.IsNullOrWhiteSpace(statutoryRetentionBasis))
                throw new ArgumentException("StatutoryRetentionBasis is required when IsExemptFromErasure is true.");
        }

        private static void ValidateIdentifier(string value, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(value) || !IdentifierPattern.IsMatch(value.Trim()))
                throw new ArgumentException($"Invalid SQL identifier in {fieldName}.");
        }

        private static List<DiscoveredColumnDto> DiscoverInternalDataPrincipalColumns(
            Dictionary<string, Guid> mappingLookup,
            string? schemaFilter,
            string? tableFilter)
        {
            var internalCols = new[]
            {
                ("dbo", "DataPrincipals", "FullName", "nvarchar", true),
                ("dbo", "DataPrincipals", "DisplayName", "nvarchar", true),
                ("dbo", "DataPrincipals", "Email", "nvarchar", true),
                ("dbo", "DataPrincipals", "Mobile", "nvarchar", true),
                ("dbo", "DataPrincipals", "DateOfBirth", "datetime2", true)
            };

            return internalCols
                .Where(c => (string.IsNullOrWhiteSpace(schemaFilter) || c.Item1.Equals(schemaFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                          && (string.IsNullOrWhiteSpace(tableFilter) || c.Item2.Contains(tableFilter.Trim(), StringComparison.OrdinalIgnoreCase)))
                .Select(c =>
                {
                    var key = $"{c.Item1}.{c.Item2}.{c.Item3}".ToLowerInvariant();
                    var mapped = mappingLookup.TryGetValue(key, out var id);
                    return new DiscoveredColumnDto(c.Item1, c.Item2, c.Item3, c.Item4, c.Item5, mapped, mapped ? id : null);
                })
                .ToList();
        }

        private static void ValidateSqlConnectionString(string connectionString)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
                throw new ArgumentException("Server and Initial Catalog are required.");
            if (builder.IntegratedSecurity || !string.IsNullOrWhiteSpace(builder.AttachDBFilename) || !builder.Encrypt)
                throw new ArgumentException("Connection string violates TLS or security policy.");

            var host = builder.DataSource.Split(',')[0].Split('\\')[0].Trim().Trim('[', ']');
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Localhost target is not permitted.");

            if (IPAddress.TryParse(host, out var ip))
            {
                if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
                    throw new ArgumentException("Restricted IP address is not permitted.");

                var bytes = ip.GetAddressBytes();
                if (ip.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
                {
                    if (bytes[0] == 10 || bytes[0] == 127
                        || (bytes[0] == 169 && bytes[1] == 254)
                        || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                        || (bytes[0] == 192 && bytes[1] == 168))
                    {
                        throw new ArgumentException("Private or link-local IP is not permitted.");
                    }
                }
            }
        }

        private static SchemaFieldMappingResponse MapToResponse(SchemaFieldMapping m)
        {
            return new SchemaFieldMappingResponse(
                m.Id,
                m.OrganizationId,
                m.DataSourceId,
                m.DataInventoryId,
                m.SchemaName,
                m.TableName,
                m.ColumnName,
                m.DataType,
                m.LookupKeyColumn,
                m.ActionOnErase,
                m.MaskStrategy,
                m.StatutoryRetentionBasis,
                m.IsExemptFromErasure,
                m.IsActive,
                m.CreatedAtUtc);
        }
    }
}