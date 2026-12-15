using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class SchemaSyncRepository : ISchemaSyncRepository
    {
        private readonly ApplicationDbContext _context;

        public SchemaSyncRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        // ---- Lease on DataSourceConfig ----

        public async Task<bool> TryClaimLeaseAsync(
            Guid dataSourceId,
            string owner,
            DateTime nowUtc,
            DateTime leaseUntilUtc,
            CancellationToken cancellationToken = default)
        {
            // Whoever updates the lease row first wins; the other update matches no row.
            var claimed = await _context.DataSourceConfigs
                .Where(d => d.Id == dataSourceId && (d.SyncLeaseUntilUtc == null || d.SyncLeaseUntilUtc < nowUtc))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SyncLeaseOwner, owner)
                    .SetProperty(d => d.SyncLeaseUntilUtc, leaseUntilUtc), cancellationToken);
            return claimed > 0;
        }

        public async Task ReleaseLeaseAsync(
            Guid dataSourceId,
            string owner,
            SyncOutcome outcome,
            string statusText,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            var source = _context.DataSourceConfigs.Where(d => d.Id == dataSourceId && d.SyncLeaseOwner == owner);

            if (outcome == SyncOutcome.Succeeded)
            {
                await source.ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.LastSyncAttemptAtUtc, nowUtc)
                    .SetProperty(d => d.LastSyncStatus, statusText)
                    .SetProperty(d => d.ConsecutiveSyncFailures, 0)
                    .SetProperty(d => d.SyncLeaseOwner, (string?)null)
                    .SetProperty(d => d.SyncLeaseUntilUtc, (DateTime?)null),
                    cancellationToken);
            }
            else if (outcome == SyncOutcome.Failed)
            {
                await source.ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.LastSyncAttemptAtUtc, nowUtc)
                    .SetProperty(d => d.LastSyncStatus, statusText)
                    .SetProperty(d => d.ConsecutiveSyncFailures, d => d.ConsecutiveSyncFailures + 1)
                    .SetProperty(d => d.SyncLeaseOwner, (string?)null)
                    .SetProperty(d => d.SyncLeaseUntilUtc, (DateTime?)null),
                    cancellationToken);
            }
            else
            {
                // Cancelled: not the source's fault, so the failure count stays.
                await source.ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.LastSyncAttemptAtUtc, nowUtc)
                    .SetProperty(d => d.LastSyncStatus, statusText)
                    .SetProperty(d => d.SyncLeaseOwner, (string?)null)
                    .SetProperty(d => d.SyncLeaseUntilUtc, (DateTime?)null),
                    cancellationToken);
            }
        }

        public async Task<List<SyncCandidateRow>> GetSyncCandidatesAsync(
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            // A source is only synced on a schedule after a person has scanned it once and reviewed its tables.
            return await _context.DataSourceConfigs.AsNoTracking()
                .Where(d => d.IsActive && !d.SyncPaused
                            && d.DbType != DataSourceDbType.Internal
                            && d.ConnectionMode == ConnectorModes.DirectTls
                            && d.LastInventoryScanAtUtc != null
                            && (d.SyncLeaseUntilUtc == null || d.SyncLeaseUntilUtc < nowUtc))
                .Select(d => new SyncCandidateRow(
                    d.Id, d.OrganizationId, d.DbType, d.SyncIntervalHours,
                    d.LastSyncAttemptAtUtc, d.LastInventoryScanAtUtc, d.ConsecutiveSyncFailures))
                .ToListAsync(cancellationToken);
        }

        // ---- Sync runs ----

        public async Task MarkInterruptedRunsAsync(
            Guid dataSourceId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            await _context.SyncRuns
                .Where(r => r.DataSourceId == dataSourceId && r.Status == SyncRunStatus.Running)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, SyncRunStatus.Failed)
                    .SetProperty(r => r.CompletedAtUtc, nowUtc)
                    .SetProperty(r => r.ErrorMessage, "Interrupted: the server stopped before this run finished."),
                    cancellationToken);
        }

        public async Task<Guid> StartRunAsync(
            SyncRun run,
            CancellationToken cancellationToken = default)
        {
            _context.SyncRuns.Add(run);
            await _context.SaveChangesAsync(cancellationToken);
            _context.Entry(run).State = EntityState.Detached;
            return run.Id;
        }

        public async Task CompleteRunAsync(
            Guid runId,
            SyncRunStatus status,
            DateTime completedAtUtc,
            SyncRunTotals t,
            string? errorMessage,
            CancellationToken cancellationToken = default)
        {
            await _context.SyncRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, status)
                .SetProperty(r => r.CompletedAtUtc, completedAtUtc)
                .SetProperty(r => r.TablesFound, t.TablesFound)
                .SetProperty(r => r.NewTables, t.NewTables)
                .SetProperty(r => r.MissingTables, t.MissingTables)
                .SetProperty(r => r.FlaggedForReReview, t.FlaggedForReReview)
                .SetProperty(r => r.SuggestionsRefreshed, t.SuggestionsRefreshed)
                .SetProperty(r => r.NewSuggestions, t.NewSuggestions)
                .SetProperty(r => r.MappingVersionNumber, t.MappingVersionNumber)
                .SetProperty(r => r.NewFindings, t.NewFindings)
                .SetProperty(r => r.ResolvedFindings, t.ResolvedFindings)
                .SetProperty(r => r.OpenBlocking, t.OpenBlocking)
                .SetProperty(r => r.OpenWarnings, t.OpenWarnings)
                .SetProperty(r => r.ErrorMessage, errorMessage),
                cancellationToken);
        }

        public async Task<SyncRun?> GetRunAsync(
            Guid runId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SyncRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        }

        public async Task<SyncRun?> GetLastRunAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SyncRuns.AsNoTracking()
                .Where(r => r.DataSourceId == dataSourceId && r.OrganizationId == organizationId)
                .OrderByDescending(r => r.StartedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<List<SyncRun>> ListRunsAsync(
            Guid organizationId,
            Guid dataSourceId,
            int take,
            CancellationToken cancellationToken = default)
        {
            return await _context.SyncRuns.AsNoTracking()
                .Where(r => r.DataSourceId == dataSourceId && r.OrganizationId == organizationId)
                .OrderByDescending(r => r.StartedAtUtc)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public async Task<int> DeleteRunsCompletedBeforeAsync(
            DateTime cutoffUtc,
            CancellationToken cancellationToken = default)
        {
            return await _context.SyncRuns
                .Where(r => r.CompletedAtUtc != null && r.CompletedAtUtc < cutoffUtc)
                .ExecuteDeleteAsync(cancellationToken);
        }

        // ---- Drift findings ----

        public async Task<List<SchemaDriftFinding>> GetFindingsForReconcileAsync(
            Guid organizationId,
            Guid dataSourceId,
            List<string> fingerprints,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaDriftFindings
                .Where(f => f.DataSourceId == dataSourceId && f.OrganizationId == organizationId
                            && (f.Status != DriftFindingStatus.Resolved || fingerprints.Contains(f.Fingerprint)))
                .ToListAsync(cancellationToken);
        }

        public async Task<List<SchemaDriftFinding>> GetFindingsAsync(
            Guid organizationId,
            Guid dataSourceId,
            bool includeResolved,
            CancellationToken cancellationToken = default)
        {
            var q = _context.SchemaDriftFindings.AsNoTracking()
                .Where(f => f.DataSourceId == dataSourceId && f.OrganizationId == organizationId);
            if (!includeResolved)
                q = q.Where(f => f.Status != DriftFindingStatus.Resolved);

            return await q
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.Status)
                .ThenBy(f => f.SchemaName)
                .ThenBy(f => f.TableName)
                .ThenBy(f => f.ColumnName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<DriftFindingStateRow>> GetUnresolvedFindingStatesAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaDriftFindings.AsNoTracking()
                .Where(f => f.DataSourceId == dataSourceId && f.OrganizationId == organizationId
                            && f.Status != DriftFindingStatus.Resolved)
                .Select(f => new DriftFindingStateRow(f.Severity, f.Status))
                .ToListAsync(cancellationToken);
        }

        public async Task<List<SchemaDriftFinding>> GetBlockingFindingsAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaDriftFindings.AsNoTracking()
                .Where(f => f.DataSourceId == dataSourceId && f.OrganizationId == organizationId
                            && f.Severity == DriftSeverity.Blocking && f.Status != DriftFindingStatus.Resolved)
                .OrderBy(f => f.SchemaName).ThenBy(f => f.TableName).ThenBy(f => f.ColumnName)
                .ToListAsync(cancellationToken);
        }

        public async Task<SchemaDriftFinding?> GetFindingForUpdateAsync(
            Guid organizationId,
            Guid findingId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaDriftFindings
                .FirstOrDefaultAsync(f => f.Id == findingId && f.OrganizationId == organizationId, cancellationToken);
        }

        public void AddFinding(SchemaDriftFinding finding)
        {
            _context.SchemaDriftFindings.Add(finding);
        }

        public void ClearTracking()
        {
            _context.ChangeTracker.Clear();
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
