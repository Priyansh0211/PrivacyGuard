using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public class ComplianceJobStep
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid ComplianceJobId { get; set; }

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        public ComplianceStepStatus Status { get; set; } = ComplianceStepStatus.Pending;

        /// <summary>
        /// The DPO-approved mapping version this step was planned on at dry run (Step 4).
        /// Null for internal sources and for steps made before Step 4.
        /// </summary>
        public Guid? MappingVersionId { get; set; }

        public int EstimatedRows { get; set; } = 0;
        public int MatchedRows { get; set; } = 0;
        public int AffectedRows { get; set; } = 0;
        public bool VerifiedZeroAfter { get; set; } = false;

        [MaxLength(1000)]
        public string? ErrorSanitized { get; set; }

        public int RetryCount { get; set; } = 0;
        public DateTime? LastAttemptAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }

        [ForeignKey(nameof(ComplianceJobId))]
        public ComplianceJob? ComplianceJob { get; set; }

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }
    }
}