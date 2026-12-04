using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public class LegalHoldRecord
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataPrincipalId { get; set; }

        public Guid? DataSourceId { get; set; }

        [Required, MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [MaxLength(120)]
        public string? CaseReference { get; set; }

        public Guid? PlacedByUserId { get; set; }
        public DateTime PlacedAtUtc { get; set; } = DateTime.UtcNow;

        public Guid? ReleasedByUserId { get; set; }
        public DateTime? ReleasedAtUtc { get; set; }

        public bool IsActive { get; set; } = true;
    }
}