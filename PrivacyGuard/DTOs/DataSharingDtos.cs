using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    public class CreateDataSharingRequestDto
    {
        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>Internal | External</summary>
        [Required, MaxLength(20)]
        public string SharingType { get; set; } = "External";

        [MaxLength(150)]
        public string? SourceDepartment { get; set; }

        /// <summary>Optional link to an existing Vendor/DataProcessor master record</summary>
        public Guid? RecipientDataProcessorId { get; set; }

        [Required, MaxLength(200)]
        public string RecipientName { get; set; } = string.Empty;

        [EmailAddress, MaxLength(200)]
        public string? RecipientContactEmail { get; set; }

        [Required]
        public Guid ConsentPurposeId { get; set; }

        /// <summary>Optional single DataPrincipal ID; null for cohort/system-level sharing</summary>
        public Guid? DataPrincipalId { get; set; }

        [Required, MaxLength(1000)]
        public string PurposeDescription { get; set; } = string.Empty;

        [Required, MaxLength(1000)]
        public string ProposedUse { get; set; } = string.Empty;

        public List<string> DataCategories { get; set; } = new();

        [Required, MinLength(1)]
        public List<string> RequestedFields { get; set; } = new();

        public List<string> RelevantSystems { get; set; } = new();

        public DateTime? ValidUntilUtc { get; set; }
    }

    public class MinimizeDataSharingDto
    {
        [Required, MinLength(1)]
        public List<string> MinimizedFields { get; set; } = new();

        [MaxLength(500)]
        public string? MinimizationJustification { get; set; }
    }

    public class ReviewDataSharingDto
    {
        /// <summary>Approved | Rejected | Returned | Escalated</summary>
        [Required, MaxLength(20)]
        public string Decision { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Remarks { get; set; }

        /// <summary>Required when Decision == "Escalated"</summary>
        public Guid? EscalateToUserId { get; set; }
    }

    public class ExecuteDisclosureDto
    {
        [Range(0, int.MaxValue)]
        public int EstimatedRecordCount { get; set; }

        [Required, MaxLength(100)]
        public string TransmissionChannel { get; set; } = "EncryptedAPI";
    }

    public class AcknowledgeDisclosureDto
    {
        [MaxLength(150)]
        public string RecipientAckReference { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? RecipientAckNotes { get; set; }
    }

    public class SharingApprovalDto
    {
        public Guid SharingApprovalId { get; set; }
        public string ApprovalStage { get; set; } = string.Empty;
        public int StageOrder { get; set; }
        public Guid? AssignedApproverUserId { get; set; }
        public Guid? ActedByUserId { get; set; }
        public string Decision { get; set; } = string.Empty;
        public string? Remarks { get; set; }
        public Guid? EscalatedToUserId { get; set; }
        public DateTime? ActedAtUtc { get; set; }
    }

    public class DisclosureEvidenceDto
    {
        public Guid DisclosureEvidenceId { get; set; }
        public Guid? PolicyEvaluationId { get; set; }
        public string FinalDecision { get; set; } = string.Empty;
        public List<string> FieldsSharedSnapshot { get; set; } = new();
        public DateTime DisclosedAtUtc { get; set; }
        public bool IsAcknowledgedByRecipient { get; set; }
        public string? RecipientAckReference { get; set; }
        public string? RecipientAckNotes { get; set; }
        public DateTime? RecipientAcknowledgedAtUtc { get; set; }
        public string EvidenceSha256Hash { get; set; } = string.Empty;
    }

    public class DisclosureRecordDto
    {
        public Guid DisclosureRecordId { get; set; }
        public Guid DataSharingRequestId { get; set; }
        public string DisclosureReference { get; set; } = string.Empty;
        public string SharingType { get; set; } = string.Empty;
        public string? SourceDepartment { get; set; }
        public Guid? RecipientDataProcessorId { get; set; }
        public string RecipientName { get; set; } = string.Empty;
        public List<string> FieldsDisclosed { get; set; } = new();
        public int EstimatedRecordCount { get; set; }
        public string TransmissionChannel { get; set; } = string.Empty;
        public Guid DisclosedByUserId { get; set; }
        public DateTime DisclosedAtUtc { get; set; }
        public DisclosureEvidenceDto? Evidence { get; set; }
    }

    public class DataSharingRequestDetailDto
    {
        public Guid DataSharingRequestId { get; set; }
        public string ReferenceNumber { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string SharingType { get; set; } = string.Empty;
        public Guid RequestedByUserId { get; set; }
        public string? RequestedByName { get; set; }
        public string? SourceDepartment { get; set; }
        public Guid? RecipientDataProcessorId { get; set; }
        public string RecipientName { get; set; } = string.Empty;
        public string? RecipientContactEmail { get; set; }
        public Guid ConsentPurposeId { get; set; }
        public Guid? DataPrincipalId { get; set; }
        public string PurposeDescription { get; set; } = string.Empty;
        public string ProposedUse { get; set; } = string.Empty;
        public List<string> DataCategories { get; set; } = new();
        public List<string> RequestedFields { get; set; } = new();
        public List<string> MinimizedFields { get; set; } = new();
        public List<string> RelevantSystems { get; set; } = new();
        public Guid? PolicyEvaluationId { get; set; }
        public string PolicyDecision { get; set; } = string.Empty;
        public string? PolicyReasonCode { get; set; }
        public string? PolicyReason { get; set; }
        public string Status { get; set; } = string.Empty;
        public string CurrentApprovalStage { get; set; } = string.Empty;
        public DateTime? ValidUntilUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public List<SharingApprovalDto> Approvals { get; set; } = new();
        public List<DisclosureRecordDto> Disclosures { get; set; } = new();
    }
}