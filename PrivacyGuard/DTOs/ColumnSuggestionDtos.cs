using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    public record ColumnSuggestionQuery(
        Guid DataSourceId,
        Guid? TableScopeId = null,
        ConfidenceTier? Tier = null,
        SuggestionStatus? Status = null,
        PersonalDataField? Field = null,
        string? Search = null);

    public record ColumnSuggestionResponse(
        Guid Id,
        Guid DataSourceId,
        Guid TableScopeId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        bool IsNullable,
        PersonalDataField SuggestedField,
        DataClassification Classification,
        int Confidence,
        ConfidenceTier Tier,
        ErasureActionType? SuggestedAction,
        MaskStrategyType SuggestedMaskStrategy,
        double? PatternMatchRatio,
        List<string> Reasons,
        SuggestionStatus Status,
        string? RejectionReason,
        Guid? AcceptedMappingId,
        DateTime? DecidedAtUtc,
        bool IsMissing);

    public record TableLookupKeyResponse(
        Guid TableScopeId,
        string SchemaName,
        string TableName,
        TableCategory Category,
        string? LookupKeyColumn,
        bool LookupKeyConfirmed);

    public record ColumnSuggestionSummary(
        int Total,
        int High,
        int Medium,
        int Low,
        int Open,
        int Accepted,
        int Rejected,
        int TablesInScope,
        int TablesWithoutLookupKey);

    public record ColumnSuggestionListResponse(
        ColumnSuggestionSummary Summary,
        List<TableLookupKeyResponse> Tables,
        List<ColumnSuggestionResponse> Items);

    public record GenerateSuggestionsResult(
        Guid DataSourceId,
        int TablesProcessed,
        int TablesSampled,
        int TablesSampleFailed,
        int Suggestions,
        int NewSuggestions,
        int MissingColumns,
        ColumnSuggestionSummary Summary,
        DateTime GeneratedAtUtc);

    /// <summary>
    /// Every field is optional: empty means "take Kavach's suggestion".
    /// Retain = keep the column on erasure (statutory reason required).
    /// </summary>
    public record AcceptColumnSuggestionRequest(
        PersonalDataField? Field = null,
        ErasureActionType? Action = null,
        MaskStrategyType? MaskStrategy = null,
        string? LookupKeyColumn = null,
        bool Retain = false,
        string? RetentionBasis = null);

    public record RejectColumnSuggestionRequest(string? Reason);

    public record SetLookupKeyRequest(string ColumnName);

    public record BulkAcceptResult(
        int Accepted,
        int SkippedNoLookupKey,
        int Failed,
        List<string> Errors);

    public record CsvImportRowError(int Line, string Message);

    public record CsvImportResult(
        int Accepted,
        int Rejected,
        int Skipped,
        List<CsvImportRowError> Errors);

    /// <summary>The two columns of a ColumnSuggestion that the summary counts (projected by the repository).</summary>
    public record ColumnSuggestionSummaryRow(ConfidenceTier Tier, SuggestionStatus Status);
}
