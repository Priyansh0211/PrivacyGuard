using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// #7 Audit Evidence for every Policy Decision evaluation (PERMIT / RESTRICT / REVIEW)
    /// </summary>
    public class PolicyEvaluationLog
    {
        [Key]
        public Guid EvaluationId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }
        public Guid DataPrincipalId { get; set; }
        public Guid ConsentPurposeId { get; set; }

        [MaxLength(100)]
        public string PurposeCode { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Operation { get; set; } = "Process";

        /// <summary>PERMIT | RESTRICT | REVIEW</summary>
        [Required]
        [MaxLength(20)]
        public string Decision { get; set; } = "REVIEW";

        [Required]
        [MaxLength(80)]
        public string ReasonCode { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        public Guid? MatchedConsentRecordId { get; set; }

        [MaxLength(100)]
        public string? MatchedReceiptId { get; set; }

        [MaxLength(150)]
        public string? RequestedBySystem { get; set; }

        [MaxLength(64)]
        public string EvidenceHash { get; set; } = string.Empty;

        public DateTime EvaluatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// #3, #4, #5, #6, #7 Transactional Outbox for Consent Withdrawal Downstream Notifications,
    /// Exponential Backoff Retries, and 2-Level Acknowledgement Tracking.
    /// </summary>
    public class ConsentWithdrawalDispatch
    {
        [Key]
        public Guid DispatchId { get; set; } = Guid.NewGuid();

        /// <summary>Idempotency key sent in X-Kavach-Event-Id header</summary>
        [Required]
        [MaxLength(100)]
        public string EventId { get; set; } = string.Empty;

        public Guid OrganizationId { get; set; }
        public Guid ConsentRecordId { get; set; }
        public Guid DataPrincipalId { get; set; }
        public Guid? DataProcessorId { get; set; }

        [ForeignKey(nameof(DataProcessorId))]
        public DataProcessor? DataProcessor { get; set; }

        /// <summary>"Webhook" | "DirectDb"</summary>
        [Required]
        [MaxLength(20)]
        public string Channel { get; set; } = "Webhook";

        public Guid? DataSourceId { get; set; }

        [ForeignKey(nameof(DataSourceId))]
        public DataSourceConfig? DataSource { get; set; }

        /// <summary>Comma-separated or JSON array of withdrawn purpose codes</summary>
        [Required]
        public string WithdrawnPurposeIdsJson { get; set; } = "[]";

        [Required]
        public string WithdrawnPurposeCodesJson { get; set; } = "[]";

        [Required]
        public string PayloadJson { get; set; } = string.Empty;

        [MaxLength(64)]
        public string PayloadSha256 { get; set; } = string.Empty;

        /// <summary>
        /// Pending -> Dispatched (Transport HTTP 200/202) -> Acknowledged (Processor confirmed erasure/stop)
        /// -> Retrying -> FailedPermanent -> SkippedNoWebhook
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string Status { get; set; } = "Pending";

        public int AttemptCount { get; set; } = 0;
        public int MaxAttempts { get; set; } = 5;
        public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastAttemptAtUtc { get; set; }

        public int? LastHttpStatusCode { get; set; }

        [MaxLength(1000)]
        public string? LastErrorMessage { get; set; }

        // Level 1 Ack: Downstream server returned 2xx
        public DateTime? DeliveredAtUtc { get; set; }

        // Level 2 Ack: Downstream processor called /ack confirming internal processing stopped
        public DateTime? AcknowledgedAtUtc { get; set; }

        [MaxLength(150)]
        public string? ProcessorAckReference { get; set; }

        [MaxLength(500)]
        public string? ProcessorAckNotes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}