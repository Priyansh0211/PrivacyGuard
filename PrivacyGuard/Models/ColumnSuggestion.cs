using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    /// <summary>Kavach's own name for a kind of personal data, the same across every customer's schema.</summary>
    public enum PersonalDataField
    {
        Other = 0,
        PersonIdentifier = 1,
        PersonName = 2,
        GuardianName = 3,
        Email = 4,
        Phone = 5,
        Address = 6,
        DateOfBirth = 7,
        Age = 8,
        Gender = 9,
        Photo = 10,
        Aadhaar = 11,
        Pan = 12,
        Passport = 13,
        VoterId = 14,
        DrivingLicence = 15,
        OtherGovtId = 16,
        BankAccount = 17,
        BankIfsc = 18,
        Upi = 19,
        PaymentCard = 20,
        Health = 21,
        CasteOrReligion = 22,
        Biometric = 23
    }

    public enum DataClassification
    {
        /// <summary>Finds the person's rows (student_id, roll_no, uhid). Used as the lookup key.</summary>
        Identifier = 0,
        Personal = 1,
        /// <summary>IDs, financial, health, caste/religion, biometric: extra care, usually Nullify.</summary>
        Sensitive = 2
    }

    public enum SuggestionStatus
    {
        Open = 0,
        Accepted = 1,
        Rejected = 2
    }

    public enum ConfidenceTier
    {
        Low = 0,     // below 60: shown as "possible"
        Medium = 1,  // 60-89: needs a person to look
        High = 2     // 90 and above: safe to bulk-accept
    }

    /// <summary>
    /// One suggested mapping for a column of an in-scope table (Step 3). Accepting it creates a
    /// SchemaFieldMapping row (or, for an identifier in a direct-personal table, sets the table's
    /// lookup key). Holds metadata and pattern statistics only, never sampled values.
    /// </summary>
    public class ColumnSuggestion
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        [Required]
        public Guid TableScopeId { get; set; }

        [Required, MaxLength(128)]
        public string SchemaName { get; set; } = string.Empty;

        [Required, MaxLength(128)]
        public string TableName { get; set; } = string.Empty;

        [Required, MaxLength(128)]
        public string ColumnName { get; set; } = string.Empty;

        [MaxLength(64)]
        public string DataType { get; set; } = string.Empty;

        public bool IsNullable { get; set; }

        // ---- Suggestion (refreshed on every generate) ----
        public PersonalDataField SuggestedField { get; set; }

        public DataClassification Classification { get; set; }

        /// <summary>0-99.</summary>
        public int Confidence { get; set; }

        public ConfidenceTier Tier { get; set; }

        /// <summary>Null for an identifier that is only the lookup key of a direct-personal table.</summary>
        public ErasureActionType? SuggestedAction { get; set; }

        public MaskStrategyType SuggestedMaskStrategy { get; set; } = MaskStrategyType.None;

        /// <summary>Share of sampled values that matched the field's pattern (0-1), or null if not sampled.</summary>
        public double? PatternMatchRatio { get; set; }

        public string ReasonsJson { get; set; } = "[]";

        // ---- Review ----
        public SuggestionStatus Status { get; set; } = SuggestionStatus.Open;

        [MaxLength(300)]
        public string? RejectionReason { get; set; }

        public Guid? AcceptedMappingId { get; set; }

        public Guid? DecidedByUserId { get; set; }

        public DateTime? DecidedAtUtc { get; set; }

        // ---- Bookkeeping ----
        /// <summary>The column was not found the last time suggestions were generated.</summary>
        public bool IsMissing { get; set; }

        public DateTime LastGeneratedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAtUtc { get; set; }

        [ForeignKey(nameof(TableScopeId))]
        public TableScope? TableScope { get; set; }
    }
}
