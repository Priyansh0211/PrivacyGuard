using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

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
}
