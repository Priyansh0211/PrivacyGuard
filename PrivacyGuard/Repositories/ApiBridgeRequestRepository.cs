using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public sealed class ApiBridgeRequestRepository : IApiBridgeRequestRepository
    {
        private readonly ApplicationDbContext _context;

        public ApiBridgeRequestRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public Task<ApiBridgeRequest?> GetLatestForStepAsync(Guid stepId, CancellationToken cancellationToken) =>
            _context.ApiBridgeRequests
                .Where(r => r.ComplianceJobStepId == stepId)
                .OrderByDescending(r => r.SentAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

        public Task<ApiBridgeRequest?> GetByIdAsync(Guid requestId, Guid organizationId, CancellationToken cancellationToken) =>
            _context.ApiBridgeRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.OrganizationId == organizationId, cancellationToken);

        public async Task AddAsync(ApiBridgeRequest request, CancellationToken cancellationToken)
        {
            _context.ApiBridgeRequests.Add(request);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken) => _context.SaveChangesAsync(cancellationToken);
    }
}
