using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class TableScopeRepository : ITableScopeRepository
    {
        private readonly ApplicationDbContext _context;

        public TableScopeRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<TableScope>> GetByDataSourceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes
                .Where(t => t.DataSourceId == dataSourceId && t.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<TableScope>> GetByDataSourceReadOnlyAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes
                .AsNoTracking()
                .Where(t => t.DataSourceId == dataSourceId && t.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);
        }

        public async Task<TableScope?> GetActiveByIdAsync(
            Guid organizationId,
            Guid tableScopeId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes
                .Include(t => t.DataSource)
                .FirstOrDefaultAsync(t => t.Id == tableScopeId && t.OrganizationId == organizationId
                                          && t.DataSource != null && t.DataSource.IsActive,
                    cancellationToken);
        }

        public async Task<List<TableScope>> GetPendingAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes
                .Where(t => t.DataSourceId == dataSourceId && t.OrganizationId == organizationId
                            && t.Decision == ScopeDecision.Pending && !t.IsMissingInLatestScan)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<TableScope>> SearchAsync(
            Guid organizationId,
            TableInventoryQuery query,
            CancellationToken cancellationToken = default)
        {
            var q = _context.TableScopes
                .AsNoTracking()
                .Include(t => t.DataSource)
                .Where(t => t.OrganizationId == organizationId && t.DataSource != null && t.DataSource.IsActive);

            if (query.DataSourceId.HasValue)
                q = q.Where(t => t.DataSourceId == query.DataSourceId.Value);
            if (!query.IncludeMissing)
                q = q.Where(t => !t.IsMissingInLatestScan);
            if (query.Category.HasValue)
                q = q.Where(t => t.SuggestedCategory == query.Category.Value);
            if (query.Decision.HasValue)
                q = q.Where(t => t.Decision == query.Decision.Value);
            if (query.OnlyNeedsReReview)
                q = q.Where(t => t.NeedsReReview);
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var s = query.Search.Trim();
                if (s.Length > 128) s = s[..128];
                q = q.Where(t => t.TableName.Contains(s) || t.SchemaName.Contains(s));
            }

            return await q
                .OrderBy(t => t.DataSource!.SourceName)
                .ThenBy(t => t.SuggestedCategory == TableCategory.DirectPersonal ? 0
                           : t.SuggestedCategory == TableCategory.LinkedPersonal ? 1
                           : t.SuggestedCategory == TableCategory.Unknown ? 2 : 3)
                .ThenBy(t => t.SchemaName)
                .ThenBy(t => t.TableName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<TableScopeSummaryRow>> GetSummaryRowsAsync(
            Guid organizationId,
            Guid? dataSourceId,
            bool includeMissing,
            CancellationToken cancellationToken = default)
        {
            var q = _context.TableScopes
                .AsNoTracking()
                .Where(t => t.OrganizationId == organizationId && t.DataSource != null && t.DataSource.IsActive);

            if (dataSourceId.HasValue)
                q = q.Where(t => t.DataSourceId == dataSourceId.Value);
            if (!includeMissing)
                q = q.Where(t => !t.IsMissingInLatestScan);

            return await q
                .Select(t => new TableScopeSummaryRow(
                    t.SuggestedCategory, t.Sensitivity, t.IsPossibleBackup, t.Decision, t.NeedsReReview, t.IsMissingInLatestScan))
                .ToListAsync(cancellationToken);
        }

        public async Task<int> CountMissingAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes.CountAsync(
                t => t.OrganizationId == organizationId && t.DataSourceId == dataSourceId && t.IsMissingInLatestScan,
                cancellationToken);
        }

        public async Task<List<TableScope>> GetInScopeAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await InScope(organizationId, dataSourceId)
                .AsNoTracking()
                .OrderBy(t => t.SchemaName).ThenBy(t => t.TableName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<string?>> GetInScopeLookupKeysAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await InScope(organizationId, dataSourceId)
                .AsNoTracking()
                .Select(t => t.LookupKeyColumn)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> AnyInScopeAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await InScope(organizationId, dataSourceId).AnyAsync(cancellationToken);
        }

        public async Task<List<DriftTableInfo>> GetDriftInfoAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes.AsNoTracking()
                .Where(t => t.DataSourceId == dataSourceId && t.OrganizationId == organizationId)
                .Select(t => new DriftTableInfo(
                    t.SchemaName, t.TableName, t.SuggestedCategory, t.Decision,
                    t.NeedsReReview, t.IsMissingInLatestScan, t.FirstSeenAtUtc))
                .ToListAsync(cancellationToken);
        }

        public async Task<TableScope?> FindByIdAsync(
            Guid tableScopeId,
            CancellationToken cancellationToken = default)
        {
            return await _context.TableScopes.FirstOrDefaultAsync(t => t.Id == tableScopeId, cancellationToken);
        }

        private IQueryable<TableScope> InScope(Guid organizationId, Guid dataSourceId) =>
            _context.TableScopes.Where(t => t.OrganizationId == organizationId && t.DataSourceId == dataSourceId
                                            && t.Decision == ScopeDecision.InScope && !t.IsMissingInLatestScan);

        public void Add(TableScope tableScope)
        {
            _context.TableScopes.Add(tableScope);
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
