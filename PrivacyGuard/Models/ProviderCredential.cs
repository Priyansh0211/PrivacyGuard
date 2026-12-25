using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// Webhook key of an external system (ERP, HMIS) that pushes data principals for one ApiBridge data source.
    /// KeyId is sent in X-Provider-Key; the secret signs "timestamp.body" (HMAC-SHA256) and is stored encrypted.
    /// </summary>
    public class ProviderCredential
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        /// <summary>The ApiBridge data source these people come from. Their keys are linked per this source.</summary>
        [Required]
        public Guid DataSourceId { get; set; }

        public DataSourceConfig? DataSource { get; set; }

        /// <summary>Imported people land in this branch (null = organisation level).</summary>
        public Guid? OrgUnitId { get; set; }

        [Required, MaxLength(120)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(64)]
        public string KeyId { get; set; } = string.Empty;

        [Required]
        public string EncryptedSecret { get; set; } = string.Empty;

        public DateTime? ExpiresAtUtc { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public Guid? CreatedByUserId { get; set; }

        public DateTime? LastUsedAtUtc { get; set; }
    }
}
