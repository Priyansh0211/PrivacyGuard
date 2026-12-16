using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>In-app notifications. New rows are saved with SaveChangesAsync.</summary>
    public interface INotificationRepository
    {
        void AddRange(IEnumerable<Notification> notifications);

        /// <summary>A person's notifications, newest first, read-only.</summary>
        Task<List<Notification>> ListForUserAsync(
            Guid organizationId,
            Guid userId,
            bool unreadOnly,
            int take,
            CancellationToken cancellationToken = default);

        Task<int> CountUnreadAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>One of the person's own notifications, tracked (it will be changed).</summary>
        Task<Notification?> GetForUserAsync(
            Guid organizationId,
            Guid userId,
            Guid notificationId,
            CancellationToken cancellationToken = default);

        /// <summary>Marks all of a person's unread notifications as read. Returns how many changed.</summary>
        Task<int> MarkAllReadAsync(
            Guid organizationId,
            Guid userId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        /// <summary>Marks every unread notification about one item as read, for everybody. Returns how many changed.</summary>
        Task<int> MarkRelatedReadAsync(
            Guid organizationId,
            string relatedEntityType,
            Guid relatedEntityId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }
}
