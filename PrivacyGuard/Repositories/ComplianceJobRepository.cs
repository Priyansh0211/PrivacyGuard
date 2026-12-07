using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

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

        public async Task<List<ComplianceJob>> ClaimDueJobsAsync(
            string workerId,
            int batchSize,
            TimeSpan leaseDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            var candidates = await _context.ComplianceJobs
                .Include(j => j.Steps)
                .ThenInclude(s => s.DataSource)
                .Where(j => j.Status == ComplianceJobStatus.Queued
                            && (j.NextAttemptAtUtc == null || j.NextAttemptAtUtc <= nowUtc)
                            && (j.LockedUntilUtc == null || j.LockedUntilUtc <= nowUtc))
                .OrderBy(j => j.NextAttemptAtUtc ?? j.CreatedAtUtc)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            foreach (var job in candidates)
            {
                job.Status = ComplianceJobStatus.Running;
                job.LockedBy = workerId;
                job.LockedUntilUtc = nowUtc.Add(leaseDuration);
                job.RetryCount += 1;
            }

            if (candidates.Count > 0)
            {
                await _context.SaveChangesAsync(cancellationToken);
            }

            return candidates;
        }

        public async Task<ComplianceJob> CreateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobs.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<ComplianceJob> UpdateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobs.Update(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<ComplianceJobStep> UpdateStepAsync(
            ComplianceJobStep step,
            CancellationToken cancellationToken = default)
        {
            _context.ComplianceJobSteps.Update(step);
            await _context.SaveChangesAsync(cancellationToken);
            return step;
        }
    }
}