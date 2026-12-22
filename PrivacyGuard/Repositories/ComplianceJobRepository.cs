using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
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

        public async Task<List<ComplianceJob>> GetByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status = null,
            CancellationToken cancellationToken = default)
        {
            var query = _context.ComplianceJobs
                .AsNoTracking()
                .Include(j => j.Steps)
                .Where(j => j.OrganizationId == organizationId);

            if (status.HasValue)
            {
                query = query.Where(j => j.Status == status.Value);
            }

            return await query
                .OrderByDescending(j => j.CreatedAtUtc)
                .ToListAsync(cancellationToken);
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
        public async Task<ComplianceJobStep> UpdateStepAsync(ComplianceJobStep step,CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobSteps.Update(step);
            await _context.SaveChangesAsync(cancellationToken);
            return step;
        }

        public void ClearTracking() => _context.ChangeTracker.Clear();
    }
}