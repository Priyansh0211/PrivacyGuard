using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    public sealed record SnapshotMapping(
        Guid MappingId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        string LookupKeyColumn,
        ErasureActionType ActionOnErase,
        MaskStrategyType MaskStrategy,
        bool IsExemptFromErasure,
        string? StatutoryRetentionBasis,
        PersonalDataField? CanonicalField,
        DataClassification? Classification,
        int? SuggestionConfidence);

    public sealed record SnapshotTable(
        string SchemaName,
        string TableName,
        string? LookupKeyColumn,
        bool LookupKeyConfirmed,
        TableSensitivity? Sensitivity);

    public sealed record MappingSnapshot(
        int FormatVersion,
        List<SnapshotMapping> Mappings,
        List<SnapshotTable> Tables);

    public sealed record MappingFieldChange(string Field, string From, string To);

    public sealed record MappingChangedColumn(string Column, List<MappingFieldChange> Changes);

    /// <summary>Difference between two snapshots, written so a DPO can read it.</summary>
    public sealed record MappingChangeSummary(
        bool IsFirstVersion,
        List<string> Added,
        List<string> Removed,
        List<MappingChangedColumn> Changed)
    {
        public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || Changed.Count > 0;
    }
}
