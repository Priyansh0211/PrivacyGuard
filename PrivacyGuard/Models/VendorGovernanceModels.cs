using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    // 1. Vendor Risk Assessment (Questionnaire, Risk Score, Evidence, Maker-Checker Approval)
    public class VendorRiskAssessment
    {
        [Key]
        public Guid VendorRiskAssessmentId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        public Guid DataProcessorId { get; set; }

        [ForeignKey(nameof(DataProcessorId))]
        public DataProcessor? DataProcessor { get; set; }

        [Required]
        [MaxLength(150)]
        public string AssessmentTitle { get; set; } = string.Empty;

        /// <summary>Configurable JSON array of questions, weights, vendor answers, and item scores</summary>
        [Required]
        public string QuestionnaireJson { get; set; } = "[]";

        /// <summary>Calculated weighted risk score (0 - 100)</summary>
        public int RiskScore { get; set; }

        /// <summary>Low | Medium | High | Critical</summary>
        [Required]
        [MaxLength(30)]
        public string RiskLevel { get; set; } = "Medium";

        /// <summary>JSON array of supporting evidence links / file references (SOC2, ISO27001, Pentest)</summary>
        public string? SupportingEvidenceJson { get; set; }

        /// <summary>Draft | Submitted | InReview | Approved | Rejected | RemediationRequired</summary>
        [Required]
        [MaxLength(40)]
        public string Status { get; set; } = "Draft";

        public Guid SubmittedByUserId { get; set; }

        [ForeignKey(nameof(SubmittedByUserId))]
        public User? SubmittedByUser { get; set; }

        public Guid? AssignedReviewerUserId { get; set; }

        [ForeignKey(nameof(AssignedReviewerUserId))]
        public User? AssignedReviewer { get; set; }

        [MaxLength(2000)]
        public string? ReviewerComments { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // 2. Sub-Processor Management (Parent-Vendor Relationship, Data Access, Review History)
    public class SubProcessor
    {
        [Key]
        public Guid SubProcessorId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        /// <summary>Parent Vendor (DataProcessorId)</summary>
        public Guid ParentDataProcessorId { get; set; }

        [ForeignKey(nameof(ParentDataProcessorId))]
        public DataProcessor? ParentDataProcessor { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(250)]
        public string LegalName { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Country { get; set; } = "IN";

        public bool DataLeavesIndia { get; set; }

        [Required]
        [MaxLength(500)]
        public string ServiceProvided { get; set; } = string.Empty;

        [Required]
        [MaxLength(1000)]
        public string DataAccessDetails { get; set; } = string.Empty;

        /// <summary>PendingApproval | Approved | Rejected | Revoked</summary>
        [Required]
        [MaxLength(40)]
        public string ApprovalStatus { get; set; } = "PendingApproval";

        /// <summary>JSON log of periodic review notes and dates</summary>
        public string? ReviewHistoryJson { get; set; }

        public DateTime? LastReviewedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // 3. Contract & DPA Management (Metadata, Effective/Expiry Dates, Obligations, Renewal Alerts)
    public class VendorContract
    {
        [Key]
        public Guid VendorContractId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        public Guid DataProcessorId { get; set; }

        [ForeignKey(nameof(DataProcessorId))]
        public DataProcessor? DataProcessor { get; set; }

        [Required]
        [MaxLength(100)]
        public string ContractNumber { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>MSA | DPA | NDA | SLA_Addendum | SCC</summary>
        [Required]
        [MaxLength(50)]
        public string ContractType { get; set; } = "DPA";

        public bool HasDpaExecuted { get; set; } = true;

        public DateTime EffectiveDateUtc { get; set; }
        public DateTime ExpiryDateUtc { get; set; }

        public bool AutoRenew { get; set; }
        public int RenewalNoticeDays { get; set; } = 30;

        /// <summary>JSON list of contractual privacy obligations (breach SLA hours, deletion SLA days, audit rights)</summary>
        public string? ObligationsJson { get; set; }

        [MaxLength(500)]
        public string? DocumentReferenceUrl { get; set; }

        /// <summary>Draft | Active | ExpiringSoon | Expired | Terminated</summary>
        [Required]
        [MaxLength(40)]
        public string Status { get; set; } = "Active";

        /// <summary>Tracks when the last expiry/renewal alert notification was sent</summary>
        public DateTime? LastRenewalAlertSentAtUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // 4. Periodic Review & Issue Tracking
    public class VendorReview
    {
        [Key]
        public Guid VendorReviewId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        public Guid DataProcessorId { get; set; }

        [ForeignKey(nameof(DataProcessorId))]
        public DataProcessor? DataProcessor { get; set; }

        /// <summary>Annual | SemiAnnual | Quarterly | AdHoc_Incident</summary>
        [Required]
        [MaxLength(50)]
        public string ReviewType { get; set; } = "Annual";

        public DateTime ScheduledDateUtc { get; set; }
        public DateTime? CompletedDateUtc { get; set; }

        public Guid? ReviewerUserId { get; set; }

        [ForeignKey(nameof(ReviewerUserId))]
        public User? Reviewer { get; set; }

        /// <summary>Scheduled | InProgress | Completed | Overdue</summary>
        [Required]
        [MaxLength(40)]
        public string Status { get; set; } = "Scheduled";

        /// <summary>Pass | PassWithObservations | ActionRequired | Fail</summary>
        [MaxLength(40)]
        public string? Outcome { get; set; }

        /// <summary>JSON array of tracked compliance/security findings & remediation due dates</summary>
        public string? TrackedIssuesJson { get; set; }

        [MaxLength(2000)]
        public string? SummaryNotes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // 5. Vendor Offboarding (Access Closure, Data Return/Deletion Evidence)
    public class VendorOffboarding
    {
        [Key]
        public Guid VendorOffboardingId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        public Guid DataProcessorId { get; set; }

        [ForeignKey(nameof(DataProcessorId))]
        public DataProcessor? DataProcessor { get; set; }

        [Required]
        [MaxLength(1000)]
        public string Reason { get; set; } = string.Empty;

        public Guid InitiatedByUserId { get; set; }

        [ForeignKey(nameof(InitiatedByUserId))]
        public User? InitiatedByUser { get; set; }

        /// <summary>Initiated | AccessRevoked | DataDeletionPending | VerifiedAndClosed</summary>
        [Required]
        [MaxLength(40)]
        public string Status { get; set; } = "Initiated";

        // Checklist flags
        public bool ApiKeysAndWebhooksRevoked { get; set; }
        public bool SystemAccessClosed { get; set; }
        public DateTime? AccessClosedAtUtc { get; set; }

        /// <summary>Returned | Deleted | Both | NotApplicable</summary>
        [MaxLength(40)]
        public string DataDispositionAction { get; set; } = "Deleted";

        /// <summary>URL or document reference of signed Certificate of Destruction / Data Return</summary>
        [MaxLength(500)]
        public string? DeletionEvidenceUrl { get; set; }

        /// <summary>SHA-256 hash of deletion certificate for tamper-evident audit proof</summary>
        [MaxLength(128)]
        public string? DeletionCertificateSha256 { get; set; }

        public DateTime? DataDeletionVerifiedAtUtc { get; set; }

        public Guid? VerifiedByUserId { get; set; }

        [ForeignKey(nameof(VerifiedByUserId))]
        public User? VerifiedByUser { get; set; }

        [MaxLength(2000)]
        public string? ClosureNotes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAtUtc { get; set; }
    }
}