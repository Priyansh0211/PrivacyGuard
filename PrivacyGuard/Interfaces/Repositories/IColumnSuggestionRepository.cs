using Microsoft.EntityFrameworkCore.Storage;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>
    /// Column suggestions (Step 3). "Visible" means: not missing, and its table is in scope and present.
    /// Changes are saved together with SaveChangesAsync.
    /// </summary>
    public interface IColumnSuggestionRepository
    {
        /// <summary>All suggestions of one source, tracked (for the generate upsert).</summary>
        Task<List<ColumnSuggestion>> GetByDataSourceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>One suggestion of an active source, tracked, with TableScope and its DataSource loaded.</summary>
        Task<ColumnSuggestion?> GetActiveByIdAsync(
            Guid organizationId,
            Guid suggestionId,
            CancellationToken cancellationToken = default);

        /// <summary>Filtered visible suggestions for the review screen, read-only.</summary>
        Task<List<ColumnSuggestion>> SearchVisibleAsync(
            Guid organizationId,
            ColumnSuggestionQuery query,
            CancellationToken cancellationToken = default);

        /// <summary>All visible suggestions of one source with TableScope loaded, for the CSV export.</summary>
        Task<List<ColumnSuggestion>> GetVisibleForExportAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>Ids of open, high-confidence visible suggestions: identifiers first, then by confidence.</summary>
        Task<List<Guid>> GetOpenHighConfidenceIdsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        Task<List<ColumnSuggestionSummaryRow>> GetVisibleSummaryRowsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>Open identifier suggestions of one table that only propose a lookup key (no Delete), tracked.</summary>
        Task<List<ColumnSuggestion>> GetOpenLookupKeyCandidatesAsync(
            Guid tableScopeId,
            CancellationToken cancellationToken = default);

        /// <summary>Open, visible High-tier suggestions of one source (used by the mapping-version checks).</summary>
        Task<int> CountOpenHighConfidenceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Open, non-missing, Medium/High suggestions that propose an erasure action and were created after
        /// the given time: personal-looking columns that appeared after a mapping version was approved.
        /// </summary>
        Task<List<DriftSuggestionInfo>> GetOpenActionableCreatedAfterAsync(
            Guid organizationId,
            Guid dataSourceId,
            DateTime createdAfterUtc,
            CancellationToken cancellationToken = default);

        void Add(ColumnSuggestion suggestion);

        Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

        /// <summary>Forgets every tracked entity (after a failed row in a bulk run, so the next row starts clean).</summary>
        void ClearTracking();

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }
}
