using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public class PrincipalIdentityMap
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataPrincipalId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        [Required]
        public string EncryptedExternalKey { get; set; } = string.Empty;

        [Required, MaxLength(128)]
        public string ExternalKeyHmacHash { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }
    }
}