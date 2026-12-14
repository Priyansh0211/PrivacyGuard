using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public enum MappingVersionStatus
    {
        /// <summary>Submitted by the admin, waiting for the DPO. At most one per data source.</summary>
        PendingApproval = 0,
        /// <summary>The version erasure jobs run on. At most one per data source.</summary>
        Approved = 1,
        Rejected = 2,
        /// <summary>Was approved once; a newer approved version replaced it.</summary>
        Superseded = 3,
        /// <summary>Taken back by the admin before the DPO decided.</summary>
        Withdrawn = 4
    }

    /// <summary>
    /// A frozen copy of a data source's column mappings (Step 4). Admins keep editing the live
    /// SchemaFieldMappings; erasure jobs run only on the approved snapshot, so what the DPO signed
    /// is exactly what touches the customer's database. Holds mapping metadata, never row data.
    /// </summary>
    public class MappingVersion
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        /// <summary>1, 2, 3 ... per data source.</summary>
        public int VersionNumber { get; set; }

        public MappingVersionStatus Status { get; set; } = MappingVersionStatus.PendingApproval;

        /// <summary>The mappings and table lookup keys as they were when submitted (JSON).</summary>
        [Required]
        public string SnapshotJson { get; set; } = "{}";

        /// <summary>SHA-256 (hex) of the snapshot's content; checked again at approval and at run time.</summary>
        [Required, MaxLength(64)]
        public string SnapshotHash { get; set; } = string.Empty;

        public int MappingCount { get; set; }

        public int TableCount { get; set; }

        /// <summary>Columns kept on purpose (statutory retention).</summary>
        public int ExemptCount { get; set; }

        public int SensitiveCount { get; set; }

        /// <summary>What changed against the previously approved version (JSON).</summary>
        public string ChangeSummaryJson { get; set; } = "{}";

        /// <summary>Things the DPO should look at, found when submitting (JSON array of text).</summary>
        public string WarningsJson { get; set; } = "[]";

        // ---- Submission ----
        public Guid SubmittedByUserId { get; set; }

        public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(500)]
        public string? SubmitNote { get; set; }

        // ---- Decision ----
        public Guid? DecidedByUserId { get; set; }

        public DateTime? DecidedAtUtc { get; set; }

        [MaxLength(500)]
        public string? DecisionNote { get; set; }

        public DateTime? SupersededAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }
    }
}
