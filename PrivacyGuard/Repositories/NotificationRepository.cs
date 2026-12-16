using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class NotificationRepository : INotificationRepository
    {
        private readonly ApplicationDbContext _context;

        public NotificationRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public void AddRange(IEnumerable<Notification> notifications)
        {
            _context.Notifications.AddRange(notifications);
        }

        public async Task<List<Notification>> ListForUserAsync(
            Guid organizationId,
            Guid userId,
            bool unreadOnly,
            int take,
            CancellationToken cancellationToken = default)
        {
            var query = _context.Notifications.AsNoTracking()
                .Where(n => n.OrganizationId == organizationId && n.RecipientUserId == userId);

            if (unreadOnly)
                query = query.Where(n => !n.IsRead);

            return await query
                .OrderByDescending(n => n.CreatedAtUtc)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public async Task<int> CountUnreadAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            return await _context.Notifications.AsNoTracking()
                .CountAsync(n => n.OrganizationId == organizationId && n.RecipientUserId == userId && !n.IsRead,
                    cancellationToken);
        }

        public async Task<Notification?> GetForUserAsync(
            Guid organizationId,
            Guid userId,
            Guid notificationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.Notifications
                .FirstOrDefaultAsync(
                    n => n.Id == notificationId && n.OrganizationId == organizationId && n.RecipientUserId == userId,
                    cancellationToken);
        }

        public async Task<int> MarkAllReadAsync(
            Guid organizationId,
            Guid userId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            return await _context.Notifications
                .Where(n => n.OrganizationId == organizationId && n.RecipientUserId == userId && !n.IsRead)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAtUtc, (DateTime?)nowUtc),
                    cancellationToken);
        }

        public async Task<int> MarkRelatedReadAsync(
            Guid organizationId,
            string relatedEntityType,
            Guid relatedEntityId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            return await _context.Notifications
                .Where(n => n.OrganizationId == organizationId
                            && n.RelatedEntityType == relatedEntityType
                            && n.RelatedEntityId == relatedEntityId
                            && !n.IsRead)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAtUtc, (DateTime?)nowUtc),
                    cancellationToken);
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
