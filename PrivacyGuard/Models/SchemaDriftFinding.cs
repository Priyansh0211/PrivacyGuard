using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// A difference between a data source's live schema and its approved mapping version (Step 5).
    /// Metadata only. A finding closes itself when a later sync no longer sees the difference.
    /// </summary>
    public class SchemaDriftFinding
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        /// <summary>The approved version the live schema was compared against.</summary>
        public Guid MappingVersionId { get; set; }

        public int MappingVersionNumber { get; set; }

        public DriftKind Kind { get; set; }

        public DriftSeverity Severity { get; set; }

        [MaxLength(128)]
        public string SchemaName { get; set; } = string.Empty;

        [MaxLength(128)]
        public string TableName { get; set; } = string.Empty;

        [MaxLength(128)]
        public string? ColumnName { get; set; }

        [MaxLength(400)]
        public string Detail { get; set; } = string.Empty;

        /// <summary>SHA-256 (hex) of version + kind + table + column: the same difference maps to the same row on every sync.</summary>
        [Required, MaxLength(64)]
        public string Fingerprint { get; set; } = string.Empty;

        public DriftFindingStatus Status { get; set; } = DriftFindingStatus.Open;

        public DateTime FirstDetectedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? ResolvedAtUtc { get; set; }

        public Guid? AcknowledgedByUserId { get; set; }

        public DateTime? AcknowledgedAtUtc { get; set; }

        [MaxLength(300)]
        public string? AcknowledgeNote { get; set; }
    }
}
