using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public class SchemaFieldMapping
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        public Guid? DataInventoryId { get; set; }

        [Required, MaxLength(128)]
        public string SchemaName { get; set; } = "dbo";

        [Required, MaxLength(128)]
        public string TableName { get; set; } = string.Empty;

        [Required, MaxLength(128)]
        public string ColumnName { get; set; } = string.Empty;

        [MaxLength(64)]
        public string DataType { get; set; } = "nvarchar";

        [Required, MaxLength(128)]
        public string LookupKeyColumn { get; set; } = string.Empty;

        public ErasureActionType ActionOnErase { get; set; } = ErasureActionType.Mask;
        public MaskStrategyType MaskStrategy { get; set; } = MaskStrategyType.RowUniqueToken;

        [MaxLength(200)]
        public string? StatutoryRetentionBasis { get; set; }

        public bool IsExemptFromErasure { get; set; } = false;

        // ---- Step 3: what this column holds, in Kavach's terms (null for mappings made by hand before Step 3) ----
        public PersonalDataField? CanonicalField { get; set; }

        public DataClassification? Classification { get; set; }

        /// <summary>Confidence of the suggestion this mapping came from (0-99), if any.</summary>
        public int? SuggestionConfidence { get; set; }

        public Guid? CreatedFromSuggestionId { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }
    }
}