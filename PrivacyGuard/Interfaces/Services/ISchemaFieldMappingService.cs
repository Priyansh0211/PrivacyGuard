using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ISchemaFieldMappingService
    {
        Task<List<DiscoveredColumnDto>> DiscoverColumnsAsync(
            Guid dataSourceId,
            Guid organizationId,
            string? schemaFilter = null,
            string? tableFilter = null,
            CancellationToken cancellationToken = default);

        Task<List<SchemaFieldMappingResponse>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            bool includeInactive = false,
            CancellationToken cancellationToken = default);

        Task<List<SchemaFieldMappingResponse>> GetByDataInventoryAsync(
            Guid dataInventoryId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMappingResponse?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMappingResponse> CreateAsync(
            Guid organizationId,
            CreateSchemaFieldMappingRequest request,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMappingResponse?> UpdateAsync(
            Guid id,
            Guid organizationId,
            UpdateSchemaFieldMappingRequest request,
            CancellationToken cancellationToken = default);

        Task<bool> DeactivateAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}