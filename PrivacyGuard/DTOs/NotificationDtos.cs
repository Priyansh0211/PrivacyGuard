using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>What a service wants to tell people. The notification service turns it into one row per person.</summary>
    public record NotificationContent(
        NotificationType Type,
        string Title,
        string Message,
        string? RelatedEntityType = null,
        Guid? RelatedEntityId = null,
        Guid? RelatedDataSourceId = null);

    public record NotificationResponse(
        Guid Id,
        NotificationType Type,
        string Title,
        string Message,
        string? RelatedEntityType,
        Guid? RelatedEntityId,
        Guid? RelatedDataSourceId,
        bool IsRead,
        DateTime CreatedAtUtc,
        DateTime? ReadAtUtc);

    public record UnreadCountResponse(int Count);
}
