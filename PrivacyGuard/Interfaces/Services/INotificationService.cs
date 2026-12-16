using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface INotificationService
    {
        /// <summary>
        /// Creates an in-app notification, and sends an email, for every active person who holds the permission
        /// (except excludeUserId). Email is best effort: a mail problem never stops the work that caused it.
        /// </summary>
        Task NotifyUsersWithPermissionAsync(
            Guid organizationId,
            string permissionSystemName,
            Guid? excludeUserId,
            NotificationContent content,
            CancellationToken cancellationToken = default);

        /// <summary>The work an alert pointed at is done (decided, withdrawn): its alerts stop showing as unread.</summary>
        Task MarkRelatedAsReadAsync(
            Guid organizationId,
            string relatedEntityType,
            Guid relatedEntityId,
            CancellationToken cancellationToken = default);

        Task<List<NotificationResponse>> ListAsync(
            Guid organizationId,
            Guid userId,
            bool unreadOnly,
            int take,
            CancellationToken cancellationToken = default);

        Task<int> CountUnreadAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>False when the person has no such notification.</summary>
        Task<bool> MarkReadAsync(
            Guid organizationId,
            Guid userId,
            Guid notificationId,
            CancellationToken cancellationToken = default);

        Task<int> MarkAllReadAsync(
            Guid organizationId,
            Guid userId,
            CancellationToken cancellationToken = default);
    }
}
