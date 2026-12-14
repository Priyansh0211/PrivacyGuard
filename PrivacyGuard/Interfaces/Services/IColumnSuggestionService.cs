using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IColumnSuggestionService
    {
        /// <summary>
        /// Builds or refreshes suggestions for every in-scope table of one source. Keeps accepted/rejected ones.
        /// keepSampledScores (used by the Step 5 background sync, which never samples): a suggestion that was scored
        /// from sampled values keeps that score while its data type is unchanged, and a table's guessed lookup key stays.
        /// </summary>
        Task<GenerateSuggestionsResult> GenerateAsync(Guid organizationId, Guid dataSourceId, bool sampleValues, CancellationToken cancellationToken = default, bool keepSampledScores = false);

        Task<ColumnSuggestionListResponse> GetAsync(Guid organizationId, ColumnSuggestionQuery query, CancellationToken cancellationToken = default);

        Task<ColumnSuggestionResponse?> AcceptAsync(Guid organizationId, Guid suggestionId, Guid? userId, AcceptColumnSuggestionRequest request, CancellationToken cancellationToken = default);

        Task<ColumnSuggestionResponse?> RejectAsync(Guid organizationId, Guid suggestionId, Guid? userId, RejectColumnSuggestionRequest request, CancellationToken cancellationToken = default);

        /// <summary>Moves a rejected suggestion back to Open.</summary>
        Task<ColumnSuggestionResponse?> ReopenAsync(Guid organizationId, Guid suggestionId, CancellationToken cancellationToken = default);

        /// <summary>Accepts every Open, High-confidence suggestion of one source whose table has a lookup key.</summary>
        Task<BulkAcceptResult> AcceptHighConfidenceAsync(Guid organizationId, Guid dataSourceId, Guid? userId, CancellationToken cancellationToken = default);

        /// <summary>Sets or changes a table's lookup key by hand. The column is checked against the live source.</summary>
        Task<TableLookupKeyResponse?> SetLookupKeyAsync(Guid organizationId, Guid tableScopeId, SetLookupKeyRequest request, CancellationToken cancellationToken = default);

        /// <summary>CSV (opens in Excel) of all suggestions of one source, with empty columns to fill in.</summary>
        Task<byte[]> ExportCsvAsync(Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        /// <summary>Applies the Decision column of an exported CSV (ACCEPT / REJECT), row by row.</summary>
        Task<CsvImportResult> ImportCsvAsync(Guid organizationId, Guid dataSourceId, Guid? userId, Stream csv, CancellationToken cancellationToken = default);
    }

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
}
