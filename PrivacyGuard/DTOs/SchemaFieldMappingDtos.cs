using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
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
}
