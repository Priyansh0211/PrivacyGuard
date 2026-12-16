using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// One in-app alert for one person (for example "a mapping version waits for your approval").
    /// It is a pointer to the work, never a copy of customer data.
    /// </summary>
    public class Notification
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid RecipientUserId { get; set; }

        public NotificationType Type { get; set; }

        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required, MaxLength(1000)]
        public string Message { get; set; } = string.Empty;

        /// <summary>What the alert is about, for example "MappingVersion". The frontend uses it to open the right page.</summary>
        [MaxLength(50)]
        public string? RelatedEntityType { get; set; }

        public Guid? RelatedEntityId { get; set; }

        /// <summary>Set when the alert belongs to one data source, so the frontend can link straight to it.</summary>
        public Guid? RelatedDataSourceId { get; set; }

        public bool IsRead { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? ReadAtUtc { get; set; }
    }
}
