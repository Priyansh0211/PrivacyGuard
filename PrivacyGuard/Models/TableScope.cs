using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    /// <summary>What Kavach's classifier thinks a table holds.</summary>
    public enum TableCategory
    {
        Unknown = 0,
        /// <summary>The table itself has personal columns (name, email, phone, DOB, IDs, ...).</summary>
        DirectPersonal = 1,
        /// <summary>No personal columns, but every row belongs to a person (FK or person key), e.g. library loans.</summary>
        LinkedPersonal = 2,
        /// <summary>No personal columns and no link to a person, e.g. a book catalogue or room list.</summary>
        NonPersonal = 3
    }

    public enum TableSensitivity
    {
        Normal = 0,
        /// <summary>Government IDs, financial, health, caste/religion or biometric columns found.</summary>
        High = 1
    }

    /// <summary>The admin's decision. Only InScope tables go on to column mapping.</summary>
    public enum ScopeDecision
    {
        Pending = 0,
        InScope = 1,
        OutOfScope = 2
    }

    /// <summary>
    /// One table or view of a data source, as found by the last inventory scan, with Kavach's
    /// suggestion and the admin's scope decision. Holds metadata only, never row data.
    /// </summary>
    public class TableScope
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        [Required, MaxLength(128)]
        public string SchemaName { get; set; } = string.Empty;

        [Required, MaxLength(128)]
        public string TableName { get; set; } = string.Empty;

        /// <summary>"Table" or "View".</summary>
        [Required, MaxLength(10)]
        public string ObjectType { get; set; } = "Table";

        public long? ApproxRowCount { get; set; }

        public int ColumnCount { get; set; }

        // ---- Kavach's suggestion (overwritten on every scan) ----
        public TableCategory SuggestedCategory { get; set; } = TableCategory.Unknown;

        public TableSensitivity Sensitivity { get; set; } = TableSensitivity.Normal;

        /// <summary>Name looks like a backup or old copy (_bak, _old, temp_, _2023 ...).</summary>
        public bool IsPossibleBackup { get; set; }

        /// <summary>JSON array of short reasons shown in the UI's "Why" column.</summary>
        public string ReasonsJson { get; set; } = "[]";

        /// <summary>JSON array like ["email_id (Email)", "mobile_no (Phone)"]; Step 3 starts from these.</summary>
        public string PersonalColumnsJson { get; set; } = "[]";

        // ---- Admin's decision (kept across scans) ----
        public ScopeDecision Decision { get; set; } = ScopeDecision.Pending;

        [MaxLength(500)]
        public string? ExclusionReason { get; set; }

        public Guid? DecidedByUserId { get; set; }

        public DateTime? DecidedAtUtc { get; set; }

        /// <summary>Set when a later scan changes the suggestion of a table that already has a decision.</summary>
        public bool NeedsReReview { get; set; }

        // ---- Lookup key (Step 3): the column that finds a person's rows in this table ----
        [MaxLength(128)]
        public string? LookupKeyColumn { get; set; }

        /// <summary>False while LookupKeyColumn is only Kavach's guess; true once a person accepted or set it.</summary>
        public bool LookupKeyConfirmed { get; set; }

        // ---- Scan bookkeeping ----
        public DateTime FirstSeenAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime LastScannedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>The table was not found in the latest scan (dropped, renamed, or the login lost access).</summary>
        public bool IsMissingInLatestScan { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAtUtc { get; set; }

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }
    }
}
