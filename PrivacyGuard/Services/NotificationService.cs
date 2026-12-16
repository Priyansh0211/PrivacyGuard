using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class NotificationService : INotificationService
    {
        private const int MaxListed = 100;

        // All mails of one notification together may take this long; the request must not wait on a slow mail server.
        private static readonly TimeSpan EmailBudget = TimeSpan.FromSeconds(20);

        private readonly INotificationRepository _notifications;
        private readonly IUserRepository _users;
        private readonly IEmailService _email;
        private readonly ILogger<NotificationService> _logger;
        private readonly bool _emailEnabled;

        public NotificationService(
            INotificationRepository notifications,
            IUserRepository users,
            IEmailService email,
            IConfiguration configuration,
            ILogger<NotificationService> logger)
        {
            _notifications = notifications;
            _users = users;
            _email = email;
            _logger = logger;

            // Mail needs the SMTP settings; without them only the in-app alert is created.
            _emailEnabled = (configuration.GetValue<bool?>("Notifications:EmailEnabled") ?? true)
                            && !string.IsNullOrWhiteSpace(configuration["EmailSettings:SmtpHost"])
                            && !string.IsNullOrWhiteSpace(configuration["EmailSettings:SenderEmail"]);
        }

        public async Task NotifyUsersWithPermissionAsync(
            Guid organizationId,
            string permissionSystemName,
            Guid? excludeUserId,
            NotificationContent content,
            CancellationToken cancellationToken = default)
        {
            var recipients = (await _users.GetUsersWithPermissionAsync(organizationId, permissionSystemName, cancellationToken))
                .Where(u => excludeUserId == null || u.UserId != excludeUserId)
                .ToList();

            if (recipients.Count == 0)
            {
                _logger.LogWarning(
                    "Nobody with permission {Permission} could be notified in organization {OrganizationId}.",
                    permissionSystemName, organizationId);
                return;
            }

            var now = DateTime.UtcNow;
            _notifications.AddRange(recipients.Select(u => new Notification
            {
                OrganizationId = organizationId,
                RecipientUserId = u.UserId,
                Type = content.Type,
                Title = Clip(content.Title, 200),
                Message = Clip(content.Message, 1000),
                RelatedEntityType = content.RelatedEntityType,
                RelatedEntityId = content.RelatedEntityId,
                RelatedDataSourceId = content.RelatedDataSourceId,
                CreatedAtUtc = now
            }));
            await _notifications.SaveChangesAsync(cancellationToken);

            if (!_emailEnabled) return;

            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(EmailBudget);

            foreach (var user in recipients.Where(u => !string.IsNullOrWhiteSpace(u.Email)))
            {
                try
                {
                    await _email.SendNotificationEmailAsync(
                        user.Email, content.Title, content.Title, content.Message, budget.Token);
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning("Notification emails stopped: the mail server did not answer in time.");
                    break;
                }
                catch (Exception ex)
                {
                    // The in-app alert already exists. Do not put the address in the log.
                    _logger.LogWarning(ex, "Notification email to user {UserId} was not sent.", user.UserId);
                }
            }
        }

        public async Task MarkRelatedAsReadAsync(
            Guid organizationId,
            string relatedEntityType,
            Guid relatedEntityId,
            CancellationToken cancellationToken = default)
        {
            await _notifications.MarkRelatedReadAsync(
                organizationId, relatedEntityType, relatedEntityId, DateTime.UtcNow, cancellationToken);
        }

        public async Task<List<NotificationResponse>> ListAsync(
            Guid organizationId,
            Guid userId,
            bool unreadOnly,
            int take,
            CancellationToken cancellationToken = default)
        {
            var rows = await _notifications.ListForUserAsync(
                organizationId, userId, unreadOnly, Math.Clamp(take, 1, MaxListed), cancellationToken);
            return rows.Select(ToResponse).ToList();
        }

        public Task<int> CountUnreadAsync(
            Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            _notifications.CountUnreadAsync(organizationId, userId, cancellationToken);

        public async Task<bool> MarkReadAsync(
            Guid organizationId, Guid userId, Guid notificationId, CancellationToken cancellationToken = default)
        {
            var notification = await _notifications.GetForUserAsync(organizationId, userId, notificationId, cancellationToken);
            if (notification == null) return false;

            if (!notification.IsRead)
            {
                notification.IsRead = true;
                notification.ReadAtUtc = DateTime.UtcNow;
                await _notifications.SaveChangesAsync(cancellationToken);
            }

            return true;
        }

        public Task<int> MarkAllReadAsync(
            Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            _notifications.MarkAllReadAsync(organizationId, userId, DateTime.UtcNow, cancellationToken);

        private static string Clip(string value, int max) =>
            value.Length > max ? value[..max] : value;

        private static NotificationResponse ToResponse(Notification n) => new(
            n.Id, n.Type, n.Title, n.Message,
            n.RelatedEntityType, n.RelatedEntityId, n.RelatedDataSourceId,
            n.IsRead, n.CreatedAtUtc, n.ReadAtUtc);
    }
}
