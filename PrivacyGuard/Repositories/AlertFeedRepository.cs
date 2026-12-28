using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;

namespace PrivacyGuard.Repositories
{
    // Small, filtered reads for the bell menu. Each one returns a count and the first few rows only.
    public class AlertFeedRepository : IAlertFeedRepository
    {
        private readonly ApplicationDbContext _context;

        public AlertFeedRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<AlertSectionDto> GetOpenGrievancesAsync(Guid organizationId, int take, BranchScope scope, CancellationToken cancellationToken = default)
        {
            var query = _context.Grievances.AsNoTracking()
                .Where(g => g.OrganizationId == organizationId && (g.Status == "Open" || g.Status == "In Progress"));
            // Same rule as the grievance list: branch users see people of their branch.
            if (!scope.IsWholeOrganization)
            {
                var units = scope.UnitIds!;
                query = query.Where(g => _context.DataPrincipals.Any(dp => dp.DataPrincipalId == g.DataPrincipalId
                    && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value)));
            }

            return new AlertSectionDto
            {
                OpenCount = await query.CountAsync(cancellationToken),
                Items = await query.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id).Take(take)
                    .Select(g => new AlertItemDto { Id = g.Id, Title = g.Subject, Status = g.Status, At = g.CreatedAt, Reference = g.ReferenceId })
                    .ToListAsync(cancellationToken)
            };
        }

        public async Task<AlertSectionDto> GetOpenBreachesAsync(Guid organizationId, int take, CancellationToken cancellationToken = default)
        {
            var query = _context.DataBreachIncidents.AsNoTracking()
                .Where(b => b.OrganizationId == organizationId && b.Status != "Closed" && b.Status != "Resolved");

            return new AlertSectionDto
            {
                OpenCount = await query.CountAsync(cancellationToken),
                Items = await query.OrderByDescending(b => b.CreatedAt).Take(take)
                    .Select(b => new AlertItemDto { Id = b.Id, Title = b.Title, Status = b.Status, At = b.CreatedAt })
                    .ToListAsync(cancellationToken)
            };
        }

        // "Waiting for review": the status mentions pending/review/submitted and is not yet decided.
        public async Task<AlertSectionDto> GetDpiasAwaitingReviewAsync(Guid organizationId, int take, CancellationToken cancellationToken = default)
        {
            var query = _context.DpiaRecords.AsNoTracking()
                .Where(d => d.OrganizationId == organizationId
                    && (d.Status.Contains("pending") || d.Status.Contains("review") || d.Status.Contains("submitted"))
                    && !d.Status.Contains("approved") && !d.Status.Contains("rejected") && !d.Status.Contains("changes"));

            return new AlertSectionDto
            {
                OpenCount = await query.CountAsync(cancellationToken),
                Items = await query.OrderByDescending(d => d.CreatedAt).Take(take)
                    .Select(d => new AlertItemDto { Id = d.Id, Title = d.Title, Status = d.Status, At = d.CreatedAt, Reference = d.ReferenceId })
                    .ToListAsync(cancellationToken)
            };
        }
    }
}
