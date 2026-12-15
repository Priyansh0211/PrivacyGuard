using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class ColumnSuggestionRepository : IColumnSuggestionRepository
    {
        private readonly ApplicationDbContext _context;

        public ColumnSuggestionRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<ColumnSuggestion>> GetByDataSourceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ColumnSuggestions
                .Where(s => s.DataSourceId == dataSourceId && s.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);
        }

        public async Task<ColumnSuggestion?> GetActiveByIdAsync(
            Guid organizationId,
            Guid suggestionId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ColumnSuggestions
                .Include(s => s.TableScope)
                .ThenInclude(t => t!.DataSource)
                .FirstOrDefaultAsync(s => s.Id == suggestionId && s.OrganizationId == organizationId
                                          && s.TableScope != null && s.TableScope.DataSource != null
                                          && s.TableScope.DataSource.IsActive,
                    cancellationToken);
        }

        public async Task<List<ColumnSuggestion>> SearchVisibleAsync(
            Guid organizationId,
            ColumnSuggestionQuery query,
            CancellationToken cancellationToken = default)
        {
            var q = Visible(organizationId, query.DataSourceId).AsNoTracking();
            if (query.TableScopeId.HasValue) q = q.Where(s => s.TableScopeId == query.TableScopeId.Value);
            if (query.Tier.HasValue) q = q.Where(s => s.Tier == query.Tier.Value);
            if (query.Status.HasValue) q = q.Where(s => s.Status == query.Status.Value);
            if (query.Field.HasValue) q = q.Where(s => s.SuggestedField == query.Field.Value);
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var term = query.Search.Trim();
                if (term.Length > 128) term = term[..128];
                q = q.Where(s => s.ColumnName.Contains(term) || s.TableName.Contains(term));
            }

            return await q
                .OrderBy(s => s.TableName)
                .ThenBy(s => s.Classification == DataClassification.Identifier ? 0 : 1)
                .ThenByDescending(s => s.Confidence)
                .ThenBy(s => s.ColumnName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<ColumnSuggestion>> GetVisibleForExportAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await Visible(organizationId, dataSourceId)
                .AsNoTracking()
                .Include(s => s.TableScope)
                .OrderBy(s => s.TableName).ThenBy(s => s.ColumnName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<Guid>> GetOpenHighConfidenceIdsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await Visible(organizationId, dataSourceId)
                .Where(s => s.Status == SuggestionStatus.Open && s.Tier == ConfidenceTier.High)
                .OrderBy(s => s.Classification == DataClassification.Identifier ? 0 : 1)
                .ThenByDescending(s => s.Confidence)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<ColumnSuggestionSummaryRow>> GetVisibleSummaryRowsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await Visible(organizationId, dataSourceId)
                .AsNoTracking()
                .Select(s => new ColumnSuggestionSummaryRow(s.Tier, s.Status))
                .ToListAsync(cancellationToken);
        }

        public async Task<List<ColumnSuggestion>> GetOpenLookupKeyCandidatesAsync(
            Guid tableScopeId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ColumnSuggestions
                .Where(x => x.TableScopeId == tableScopeId && x.Classification == DataClassification.Identifier
                            && x.Status == SuggestionStatus.Open && x.SuggestedAction == null)
                .ToListAsync(cancellationToken);
        }

        public async Task<int> CountOpenHighConfidenceAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ColumnSuggestions.AsNoTracking().CountAsync(s =>
                s.DataSourceId == dataSourceId && s.OrganizationId == organizationId
                && s.Status == SuggestionStatus.Open && !s.IsMissing && s.Tier == ConfidenceTier.High,
                cancellationToken);
        }

        public async Task<List<DriftSuggestionInfo>> GetOpenActionableCreatedAfterAsync(
            Guid organizationId,
            Guid dataSourceId,
            DateTime createdAfterUtc,
            CancellationToken cancellationToken = default)
        {
            return await _context.ColumnSuggestions.AsNoTracking()
                .Where(s => s.DataSourceId == dataSourceId && s.OrganizationId == organizationId
                            && s.Status == SuggestionStatus.Open && !s.IsMissing
                            && s.SuggestedAction != null
                            && s.Tier != ConfidenceTier.Low
                            && s.CreatedAtUtc > createdAfterUtc)
                .Select(s => new DriftSuggestionInfo(s.SchemaName, s.TableName, s.ColumnName, s.SuggestedField))
                .ToListAsync(cancellationToken);
        }

        public void Add(ColumnSuggestion suggestion)
        {
            _context.ColumnSuggestions.Add(suggestion);
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Database.BeginTransactionAsync(cancellationToken);
        }

        public void ClearTracking()
        {
            _context.ChangeTracker.Clear();
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        private IQueryable<ColumnSuggestion> Visible(Guid organizationId, Guid dataSourceId) =>
            _context.ColumnSuggestions.Where(s => s.OrganizationId == organizationId && s.DataSourceId == dataSourceId
                                                  && !s.IsMissing && s.TableScope != null
                                                  && s.TableScope.Decision == ScopeDecision.InScope
                                                  && !s.TableScope.IsMissingInLatestScan);
    }
}
