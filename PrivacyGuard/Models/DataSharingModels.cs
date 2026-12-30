using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    public class DataSharingRequest
    {
        [Key]
        public Guid DataSharingRequestId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }

        [Required]
        [MaxLength(40)]
        public string ReferenceNumber { get; set; } = string.Empty; // e.g., SHR-2026-0001

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>Internal | External</summary>
        [Required]
        [MaxLength(20)]
        public string SharingType { get; set; } = "External";

        public Guid RequestedByUserId { get; set; }

        [ForeignKey(nameof(RequestedByUserId))]
        public User? RequestedByUser { get; set; }

        [MaxLength(150)]
        public string? SourceDepartment { get; set; }

        /// <summary>Optional link to existing Vendor / DataProcessor master record</summary>
        public Guid? RecipientDataProcessorId { get; set; }

        [ForeignKey(nameof(RecipientDataProcessorId))]
        public DataProcessor? RecipientDataProcessor { get; set; }

        [Required]
        [MaxLength(200)]
        public string RecipientName { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? RecipientContactEmail { get; set; }

        /// <summary>Purpose validated via existing PolicyDecisionService</summary>
        public Guid ConsentPurposeId { get; set; }

        /// <summary>Optional specific DataPrincipal ID (null for cohort/bulk sharing)</summary>
        public Guid? DataPrincipalId { get; set; }

        [Required]
        [MaxLength(1000)]
        public string PurposeDescription { get; set; } = string.Empty;

        [Required]
        [MaxLength(1000)]
        public string ProposedUse { get; set; } = string.Empty;

        /// <summary>JSON array of data categories (e.g., ["Academic Records", "Contact Info"])</summary>
        [Required]
        public string DataCategoriesJson { get; set; } = "[]";

        /// <summary>JSON array of initially requested fields</summary>
        [Required]
        public string RequestedFieldsJson { get; set; } = "[]";

        /// <summary>JSON array of approved fields after Data Minimisation</summary>
        [Required]
        public string MinimizedFieldsJson { get; set; } = "[]";

        /// <summary>JSON array of source system names or DataInventory IDs</summary>
        [Required]
        public string RelevantSystemsJson { get; set; } = "[]";

        // Existing Policy Decision Engine Validation Result
        public Guid? PolicyEvaluationId { get; set; }

        [MaxLength(20)]
        public string PolicyDecision { get; set; } = "Pending"; // PERMIT | RESTRICT | REVIEW

        [MaxLength(80)]
        public string? PolicyReasonCode { get; set; }

        [MaxLength(500)]
        public string? PolicyReason { get; set; }

        /// <summary>
        /// Draft -> PolicyValidated -> DataMinimized -> PendingApproval -> Approved | Rejected | Returned | Escalated -> Disclosed
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string Status { get; set; } = "Draft";

        /// <summary>DataOwner | PrivacyLegal | AuthorizedApprover | Completed</summary>
        [Required]
        [MaxLength(30)]
        public string CurrentApprovalStage { get; set; } = "DataOwner";

        public DateTime? ValidUntilUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        // Navigation collections
        public ICollection<SharingApproval> Approvals { get; set; } = new List<SharingApproval>();
        public ICollection<DisclosureRecord> Disclosures { get; set; } = new List<DisclosureRecord>();
    }

    public class SharingApproval
    {
        [Key]
        public Guid SharingApprovalId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }
        public Guid DataSharingRequestId { get; set; }

        [ForeignKey(nameof(DataSharingRequestId))]
        public DataSharingRequest? DataSharingRequest { get; set; }

        /// <summary>DataOwner | PrivacyLegal | AuthorizedApprover</summary>
        [Required]
        [MaxLength(30)]
        public string ApprovalStage { get; set; } = "DataOwner";

        public int StageOrder { get; set; } = 1;

        public Guid? AssignedApproverUserId { get; set; }
        public Guid? ActedByUserId { get; set; }

        /// <summary>Pending | Approved | Rejected | Returned | Escalated</summary>
        [Required]
        [MaxLength(20)]
        public string Decision { get; set; } = "Pending";

        [MaxLength(1000)]
        public string? Remarks { get; set; }

        public Guid? EscalatedToUserId { get; set; }
        public DateTime? ActedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class DisclosureRecord
    {
        [Key]
        public Guid DisclosureRecordId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }
        public Guid DataSharingRequestId { get; set; }

        [ForeignKey(nameof(DataSharingRequestId))]
        public DataSharingRequest? DataSharingRequest { get; set; }

        [Required]
        [MaxLength(40)]
        public string DisclosureReference { get; set; } = string.Empty; // e.g., DISC-2026-0001

        /// <summary>Internal | External</summary>
        [Required]
        [MaxLength(20)]
        public string SharingType { get; set; } = "External";

        [MaxLength(150)]
        public string? SourceDepartment { get; set; }

        public Guid? RecipientDataProcessorId { get; set; }

        [Required]
        [MaxLength(200)]
        public string RecipientName { get; set; } = string.Empty;

        [Required]
        public string FieldsDisclosedJson { get; set; } = "[]";

        public int EstimatedRecordCount { get; set; }

        [MaxLength(100)]
        public string TransmissionChannel { get; set; } = "EncryptedAPI";

        public Guid DisclosedByUserId { get; set; }
        public DateTime DisclosedAtUtc { get; set; } = DateTime.UtcNow;

        public DisclosureEvidence? Evidence { get; set; }
    }

    public class DisclosureEvidence
    {
        [Key]
        public Guid DisclosureEvidenceId { get; set; } = Guid.NewGuid();

        public Guid OrganizationId { get; set; }
        public Guid DataSharingRequestId { get; set; }
        public Guid DisclosureRecordId { get; set; }

        [ForeignKey(nameof(DisclosureRecordId))]
        public DisclosureRecord? DisclosureRecord { get; set; }

        public Guid? PolicyEvaluationId { get; set; }

        [Required]
        [MaxLength(30)]
        public string FinalDecision { get; set; } = "Approved";

        [Required]
        public string ApprovalChainSnapshotJson { get; set; } = "[]";

        [Required]
        public string FieldsSharedSnapshotJson { get; set; } = "[]";

        public DateTime DisclosedAtUtc { get; set; }

        public bool IsAcknowledgedByRecipient { get; set; } = false;

        [MaxLength(150)]
        public string? RecipientAckReference { get; set; }

        [MaxLength(500)]
        public string? RecipientAckNotes { get; set; }

        public DateTime? RecipientAcknowledgedAtUtc { get; set; }

        [Required]
        [MaxLength(64)]
        public string EvidenceSha256Hash { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}