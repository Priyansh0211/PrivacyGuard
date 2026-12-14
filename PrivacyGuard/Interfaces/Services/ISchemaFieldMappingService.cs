using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public record DiscoveredColumnDto(
        string SchemaName,
        string TableName,
        string ColumnName,
        string SqlDataType,
        bool IsNullable,
        bool AlreadyMapped,
        Guid? ExistingMappingId);

    public record CreateSchemaFieldMappingRequest(
        Guid DataSourceId,
        Guid? DataInventoryId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string? DataType,
        string LookupKeyColumn,
        ErasureActionType ActionOnErase,
        MaskStrategyType MaskStrategy,
        string? StatutoryRetentionBasis,
        bool IsExemptFromErasure);

    public record UpdateSchemaFieldMappingRequest(
        Guid? DataInventoryId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string? DataType,
        string LookupKeyColumn,
        ErasureActionType ActionOnErase,
        MaskStrategyType MaskStrategy,
        string? StatutoryRetentionBasis,
        bool IsExemptFromErasure,
        bool IsActive);

    public record SchemaFieldMappingResponse(
        Guid Id,
        Guid OrganizationId,
        Guid DataSourceId,
        Guid? DataInventoryId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        string LookupKeyColumn,
        ErasureActionType ActionOnErase,
        MaskStrategyType MaskStrategy,
        string? StatutoryRetentionBasis,
        bool IsExemptFromErasure,
        bool IsActive,
        DateTime CreatedAtUtc,
        PersonalDataField? CanonicalField = null,
        DataClassification? Classification = null,
        int? SuggestionConfidence = null);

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