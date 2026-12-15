using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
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
