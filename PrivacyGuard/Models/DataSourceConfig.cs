using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public class DataSourceConfig
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid? OrgUnitId { get; set; }

        [Required, MaxLength(120)]
        public string SourceName { get; set; } = string.Empty;

        public DataSourceDbType DbType { get; set; } = DataSourceDbType.SqlServer;

        [MaxLength(40)]
        public string ConnectionMode { get; set; } = "DirectTls";

        public string? EncryptedDiscoveryConnStr { get; set; }
        public string? EncryptedExecutionConnStr { get; set; }

        [MaxLength(40)]
        public string LastHealthStatus { get; set; } = "Unknown";

        public DateTime? LastCheckedAtUtc { get; set; }

        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public ICollection<SchemaFieldMapping> FieldMappings { get; set; } = new List<SchemaFieldMapping>();
        public ICollection<PrincipalIdentityMap> IdentityMaps { get; set; } = new List<PrincipalIdentityMap>();
    }
}