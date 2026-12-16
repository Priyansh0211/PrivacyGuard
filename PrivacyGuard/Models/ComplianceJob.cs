using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public class ComplianceJob
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid? DataPrincipalId { get; set; }
        public Guid? SourceRequestId { get; set; }

        public ComplianceJobType JobType { get; set; }
        public ComplianceJobStatus Status { get; set; } = ComplianceJobStatus.PendingDryRun;

        public string? DryRunSummaryJson { get; set; }
        // Jisne job banaya (dry run chalaya). Wo khud is job ko approve nahi kar sakta. Null = system (retention policy).
        public Guid? RequestedByUserId { get; set; }
        public Guid? ApprovedByUserId { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }

        [MaxLength(120)]
        public string? LockedBy { get; set; }
        public DateTime? LockedUntilUtc { get; set; }
        public DateTime? NextAttemptAtUtc { get; set; }
        public int RetryCount { get; set; } = 0;

        [MaxLength(100)]
        public string? CorrelationId { get; set; }

        [Required, MaxLength(150)]
        public string IdempotencyKey { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAtUtc { get; set; }

        public ICollection<ComplianceJobStep> Steps { get; set; } = new List<ComplianceJobStep>();
    }
}