using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;
using System.Data;
using Microsoft.Data.SqlClient;

namespace PrivacyGuard.Repositories
{
    public class ComplianceJobRepository : IComplianceJobRepository
    {
        private readonly ApplicationDbContext _context;

        public ComplianceJobRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<ComplianceJob?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ComplianceJobs
                .Include(j => j.Steps)
                .ThenInclude(s => s.DataSource)
                .FirstOrDefaultAsync(
                    j => j.Id == id && j.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<List<ComplianceJob>> GetBySourceRequestAsync(
            Guid sourceRequestId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ComplianceJobs
                .AsNoTracking()
                .Where(j => j.OrganizationId == organizationId && j.SourceRequestId == sourceRequestId)
                .OrderByDescending(j => j.CreatedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<ComplianceJob?> GetByIdempotencyKeyAsync(
            string idempotencyKey,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.ComplianceJobs
                .Include(j => j.Steps)
                .ThenInclude(s => s.DataSource)
                .FirstOrDefaultAsync(
                    j => j.IdempotencyKey == idempotencyKey && j.OrganizationId == organizationId,
                    cancellationToken);
        }

        // Branch users see jobs for people in their branch. Jobs with no person are left out for them.
        private IQueryable<ComplianceJob> InBranch(IQueryable<ComplianceJob> query, BranchScope scope)
        {
            if (scope.IsWholeOrganization) return query;
            var units = scope.UnitIds!;
            return query.Where(j => j.DataPrincipalId != null && _context.DataPrincipals.Any(dp =>
                dp.DataPrincipalId == j.DataPrincipalId && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value)));
        }

        public async Task<List<ComplianceJob>> GetByOrganizationAsync(
            Guid organizationId,
            BranchScope scope,
            ComplianceJobStatus? status = null,
            CancellationToken cancellationToken = default)
        {
            var query = InBranch(_context.ComplianceJobs
                .AsNoTracking()
                .Include(j => j.Steps)
                .Where(j => j.OrganizationId == organizationId), scope);

            if (status.HasValue)
            {
                query = query.Where(j => j.Status == status.Value);
            }

            return await query
                .OrderByDescending(j => j.CreatedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<(List<ComplianceJob> Rows, int TotalCount)> GetPageByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status,
            string? search,
            int page,
            int pageSize,
            BranchScope scope,
            CancellationToken cancellationToken = default)
        {
            var query = InBranch(_context.ComplianceJobs.AsNoTracking().Where(j => j.OrganizationId == organizationId), scope);

            if (status.HasValue)
                query = query.Where(j => j.Status == status.Value);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var text = search.Trim();
                if (Guid.TryParse(text, out var id))
                    query = query.Where(j => j.Id == id || j.DataPrincipalId == id);
                else
                    query = query.Where(j => _context.DataPrincipals.Any(dp =>
                        dp.DataPrincipalId == j.DataPrincipalId &&
                        (dp.ReferenceId.Contains(text) || (dp.FullName != null && dp.FullName.Contains(text)))));
            }

            var total = await query.CountAsync(cancellationToken);
            var rows = await query
                .OrderByDescending(j => j.CreatedAtUtc)
                .ThenByDescending(j => j.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Include(j => j.Steps)
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
            return (rows, total);
        }

        public async Task<ComplianceJob?> ClaimNextJobAsync(string workerId,TimeSpan leaseDuration,DateTime nowUtc,Guid? organizationId = null,
            CancellationToken cancellationToken = default)
        {
            const string sql = @"
            ;WITH next_job AS (
                SELECT TOP (1) *
                FROM dbo.ComplianceJobs WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE ( Status = @queued
                        OR (Status = @running AND LockedUntilUtc IS NOT NULL AND LockedUntilUtc < @now) )
                  AND (NextAttemptAtUtc IS NULL OR NextAttemptAtUtc <= @now)
                  AND (@org IS NULL OR OrganizationId = @org)
                ORDER BY COALESCE(NextAttemptAtUtc, CreatedAtUtc)
            )
            UPDATE next_job
               SET Status = @running,
                   LockedBy = @worker,
                   LockedUntilUtc = @lease,
                   RetryCount = RetryCount + 1
            OUTPUT inserted.Id;";

            var connection = _context.Database.GetDbConnection();
            var wasClosed = connection.State != ConnectionState.Open;
            if (wasClosed) await connection.OpenAsync(cancellationToken);

            Guid? claimedId = null;
            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.Parameters.Add(new SqlParameter("@queued", SqlDbType.Int) { Value = (int)ComplianceJobStatus.Queued });
                cmd.Parameters.Add(new SqlParameter("@running", SqlDbType.Int) { Value = (int)ComplianceJobStatus.Running });
                cmd.Parameters.Add(new SqlParameter("@now", SqlDbType.DateTime2) { Value = nowUtc });
                cmd.Parameters.Add(new SqlParameter("@lease", SqlDbType.DateTime2) { Value = nowUtc.Add(leaseDuration) });
                cmd.Parameters.Add(new SqlParameter("@worker", SqlDbType.NVarChar, 100) { Value = workerId });
                cmd.Parameters.Add(new SqlParameter("@org", SqlDbType.UniqueIdentifier)
                {
                    Value = organizationId.HasValue ? organizationId.Value : DBNull.Value
                });

                var result = await cmd.ExecuteScalarAsync(cancellationToken);
                if (result is Guid g) claimedId = g;
            }
            finally
            {
                if (wasClosed) await connection.CloseAsync();
            }

            if (claimedId == null) return null;

            // Raw SQL ke baad fresh state load karo
            _context.ChangeTracker.Clear();
            return await _context.ComplianceJobs
                .Include(j => j.Steps)
                .ThenInclude(s => s.DataSource)
                .FirstOrDefaultAsync(j => j.Id == claimedId.Value, cancellationToken);
        }

        public async Task<bool> TryExtendLeaseAsync(
            Guid jobId, string workerId, DateTime newLeaseUntilUtc, CancellationToken cancellationToken = default)
        {
            var rows = await _context.ComplianceJobs
                .Where(j => j.Id == jobId && j.LockedBy == workerId && j.Status == ComplianceJobStatus.Running)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.LockedUntilUtc, newLeaseUntilUtc), cancellationToken);
            return rows > 0;
        }

        public async Task<bool> CompleteAttemptAsync(
            Guid jobId, string workerId, ComplianceJobStatus newStatus,
            DateTime? nextAttemptAtUtc, DateTime? completedAtUtc, CancellationToken cancellationToken = default)
        {
            var rows = await _context.ComplianceJobs
                .Where(j => j.Id == jobId && j.LockedBy == workerId && j.Status == ComplianceJobStatus.Running)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, newStatus)
                    .SetProperty(j => j.NextAttemptAtUtc, nextAttemptAtUtc)
                    .SetProperty(j => j.CompletedAtUtc, completedAtUtc)
                    .SetProperty(j => j.LockedBy, (string?)null)
                    .SetProperty(j => j.LockedUntilUtc, (DateTime?)null),
                    cancellationToken);
            return rows > 0;
        }
        public Task UndoAttemptCountAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            _context.ComplianceJobs
                .Where(j => j.Id == jobId && j.RetryCount > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.RetryCount, j => j.RetryCount - 1), cancellationToken);

        public Task WakeAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default) =>
            _context.ComplianceJobs
                .Where(j => j.Id == jobId && j.OrganizationId == organizationId && j.Status == ComplianceJobStatus.Queued)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.NextAttemptAtUtc, DateTime.UtcNow), cancellationToken);

        public async Task<ComplianceJob> CreateAsync(ComplianceJob entity,CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobs.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }
        public async Task<ComplianceJob> UpdateAsync(ComplianceJob entity,CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobs.Update(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }
        public Task<ComplianceJobStep?> GetStepWithJobAsync(Guid stepId, Guid organizationId, CancellationToken cancellationToken = default) =>
            _context.ComplianceJobSteps
                .Include(s => s.ComplianceJob)
                .Include(s => s.DataSource)
                .FirstOrDefaultAsync(s => s.Id == stepId && s.OrganizationId == organizationId, cancellationToken);

        public async Task<(List<ErasureTaskListItem> Rows, int TotalCount)> GetErasureTasksPageAsync(
            Guid organizationId, bool openOnly, int page, int pageSize, BranchScope scope, CancellationToken cancellationToken = default, Guid? stepId = null)
        {
            var steps = _context.ComplianceJobSteps.AsNoTracking()
                .Where(s => s.OrganizationId == organizationId && s.ManualTaskCreatedAtUtc != null);
            if (!scope.IsWholeOrganization)
            {
                var units = scope.UnitIds!;
                steps = steps.Where(s => _context.ComplianceJobs.Any(j => j.Id == s.ComplianceJobId && j.DataPrincipalId != null
                    && _context.DataPrincipals.Any(dp => dp.DataPrincipalId == j.DataPrincipalId
                        && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value))));
            }
            if (stepId.HasValue)
                steps = steps.Where(s => s.Id == stepId.Value);
            if (openOnly)
                steps = steps.Where(s => s.Status == ComplianceStepStatus.AwaitingAction);

            var total = await steps.CountAsync(cancellationToken);

            var rows = await (
                    from s in steps
                    join j in _context.ComplianceJobs on s.ComplianceJobId equals j.Id
                    join dp in _context.DataPrincipals on j.DataPrincipalId equals dp.DataPrincipalId into dpj
                    from dp in dpj.DefaultIfEmpty()
                    join pr in _context.PrivacyRequests on j.SourceRequestId equals pr.RequestId into prj
                    from pr in prj.DefaultIfEmpty()
                    orderby s.ManualTaskCreatedAtUtc descending, s.Id descending
                    select new
                    {
                        s.Id, s.ComplianceJobId, j.JobType, j.DataPrincipalId,
                        PrincipalReference = dp != null ? dp.ReferenceId : null,
                        PrincipalName = dp != null ? dp.FullName : null,
                        j.SourceRequestId,
                        RequestReference = pr != null ? pr.ReferenceId : null,
                        Due = pr != null ? (DateTime?)pr.TargetResolutionDate : null,
                        s.DataSourceId,
                        SourceName = s.DataSource != null ? s.DataSource.SourceName : null,
                        s.Status, s.MatchedRows, s.ManualTaskCreatedAtUtc, s.ManualTaskDoneAtUtc, s.ManualTaskNote
                    })
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return (rows.Select(r => new ErasureTaskListItem(
                r.Id, r.ComplianceJobId, r.JobType.ToString(), r.DataPrincipalId, r.PrincipalReference, r.PrincipalName,
                r.SourceRequestId, r.RequestReference, r.Due, r.DataSourceId, r.SourceName, r.Status.ToString(),
                r.MatchedRows, r.ManualTaskCreatedAtUtc, r.ManualTaskDoneAtUtc, r.ManualTaskNote)).ToList(), total);
        }

        public Task RequeueAfterManualTaskAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default) =>
            _context.ComplianceJobs
                .Where(j => j.Id == jobId && j.OrganizationId == organizationId && j.Status == ComplianceJobStatus.AwaitingAction)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, ComplianceJobStatus.Queued)
                    .SetProperty(j => j.NextAttemptAtUtc, DateTime.UtcNow), cancellationToken);

        public async Task<ComplianceJobStep> UpdateStepAsync(ComplianceJobStep step,CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobSteps.Update(step);
            await _context.SaveChangesAsync(cancellationToken);
            return step;
        }

        public void ClearTracking() => _context.ChangeTracker.Clear();
    }
}