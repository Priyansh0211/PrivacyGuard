using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public enum DriftKind
    {
        /// <summary>A table in the approved mappings is gone from the source.</summary>
        ApprovedTableMissing = 1,
        /// <summary>A column in the approved mappings is gone from its table.</summary>
        ApprovedColumnMissing = 2,
        /// <summary>The column that finds a person's rows no longer exists.</summary>
        LookupKeyMissing = 3,
        /// <summary>A mapped column now has another data type than when it was approved.</summary>
        ColumnTypeChanged = 4,
        /// <summary>The approved snapshot no longer matches its stored hash.</summary>
        ApprovedVersionIntegrity = 5,
        /// <summary>A new table that looks like personal data appeared after the approval.</summary>
        NewPersonalTable = 6,
        /// <summary>New columns that look like personal data appeared after the approval.</summary>
        NewPersonalColumns = 7,
        /// <summary>Kavach now classifies an already-decided table differently.</summary>
        TableNeedsReReview = 8
    }

    public enum DriftSeverity
    {
        /// <summary>A person should look at it; erasure still runs.</summary>
        Warning = 0,
        /// <summary>Erasure on the approved version would fail or miss data until this is fixed.</summary>
        Blocking = 1
    }

    public enum DriftFindingStatus
    {
        Open = 0,
        /// <summary>A person has seen a warning. Never used for blocking findings.</summary>
        Acknowledged = 1,
        /// <summary>The condition is gone (schema fixed, or a newer version replaced the approved one).</summary>
        Resolved = 2
    }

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
