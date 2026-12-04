using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface ISchemaFieldMappingRepository
    {
        Task<List<SchemaFieldMapping>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            bool includeInactive = false,
            CancellationToken cancellationToken = default);

        Task<List<SchemaFieldMapping>> GetByDataInventoryAsync(
            Guid dataInventoryId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMapping?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<bool> ExistsColumnMappingAsync(
            Guid dataSourceId,
            string schemaName,
            string tableName,
            string columnName,
            Guid? excludeId = null,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMapping> CreateAsync(
            SchemaFieldMapping entity,
            CancellationToken cancellationToken = default);

        Task<SchemaFieldMapping> UpdateAsync(
            SchemaFieldMapping entity,
            CancellationToken cancellationToken = default);

        Task<bool> DeactivateAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}