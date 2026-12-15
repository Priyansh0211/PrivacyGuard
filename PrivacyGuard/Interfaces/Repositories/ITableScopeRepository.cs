using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Table inventory rows (Step 2). Changes are saved together with SaveChangesAsync.</summary>
    public interface ITableScopeRepository
    {
        /// <summary>All rows of one source, tracked (for the scan's upsert).</summary>
        Task<List<TableScope>> GetByDataSourceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>All rows of one source, read-only.</summary>
        Task<List<TableScope>> GetByDataSourceReadOnlyAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>One row of an active source, tracked, with its DataSource loaded.</summary>
        Task<TableScope?> GetActiveByIdAsync(
            Guid organizationId,
            Guid tableScopeId,
            CancellationToken cancellationToken = default);

        /// <summary>Pending, present rows of one source, tracked.</summary>
        Task<List<TableScope>> GetPendingAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>Filtered list for the inventory screen, read-only, with DataSource loaded.</summary>
        Task<List<TableScope>> SearchAsync(
            Guid organizationId,
            TableInventoryQuery query,
            CancellationToken cancellationToken = default);

        /// <summary>Rows for the summary counts (all sources when dataSourceId is null).</summary>
        Task<List<TableScopeSummaryRow>> GetSummaryRowsAsync(
            Guid organizationId,
            Guid? dataSourceId,
            bool includeMissing,
            CancellationToken cancellationToken = default);

        Task<int> CountMissingAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>In-scope, present rows of one source, read-only, ordered by schema and table.</summary>
        Task<List<TableScope>> GetInScopeAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>Lookup key of every in-scope table of one source (null where not set yet).</summary>
        Task<List<string?>> GetInScopeLookupKeysAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>True when the source has at least one in-scope, present table.</summary>
        Task<bool> AnyInScopeAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>What the drift detector needs to know about every table of a source.</summary>
        Task<List<DriftTableInfo>> GetDriftInfoAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>One row by id, tracked.</summary>
        Task<TableScope?> FindByIdAsync(
            Guid tableScopeId,
            CancellationToken cancellationToken = default);

        void Add(TableScope tableScope);

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }
}
