using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs
{
    // 1. Vendor Registry & Lifecycle
    public class CreateVendorRequestDto
    {
        [Required, MaxLength(200)]
        public string ProcessorName { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string Code { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Relationship { get; set; } = "Processor"; // Processor | JointController | Vendor

        [MaxLength(250)]
        public string LegalName { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Country { get; set; } = "IN";

        public bool DataLeavesIndia { get; set; }

        [MaxLength(2000)]
        public string? ServiceDescription { get; set; }

        [MaxLength(1000)]
        public string? ProcessingPurposeSummary { get; set; }

        public List<string> SharedDataCategories { get; set; } = new();
        public List<Guid> ConnectedSystemIds { get; set; } = new();

        [MaxLength(200)]
        public string? PrimaryContactName { get; set; }

        [EmailAddress, MaxLength(200)]
        public string? PrimaryContactEmail { get; set; }

        public Guid? BusinessOwnerUserId { get; set; }

        [MaxLength(500)]
        public string? WebhookUrl { get; set; }
        public bool IsWebhookActive { get; set; } = false;
        public int TimeoutSeconds { get; set; } = 10;
    }

    public class UpdateVendorRegistryDto : CreateVendorRequestDto
    {
        public DateTime? NextPeriodicReviewDateUtc { get; set; }
    }

    public class TransitionVendorLifecycleDto
    {
        [Required, MaxLength(50)]
        public string TargetStatus { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Remarks { get; set; }
    }

    public class VendorSummaryDto
    {
        public Guid DataProcessorId { get; set; }
        public string ProcessorName { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string LegalName { get; set; } = string.Empty;
        public string Relationship { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public bool DataLeavesIndia { get; set; }
        public string LifecycleStatus { get; set; } = string.Empty;
        public string CurrentRiskLevel { get; set; } = string.Empty;
        public int? LatestRiskScore { get; set; }
        public Guid? BusinessOwnerUserId { get; set; }
        public string? BusinessOwnerName { get; set; }
        public DateTime? NextPeriodicReviewDateUtc { get; set; }
        public int ActiveContractsCount { get; set; }
        public int SubProcessorsCount { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    public class VendorDetailDto : VendorSummaryDto
    {
        public string Location { get; set; } = string.Empty;
        public string? ServiceDescription { get; set; }
        public string? ProcessingPurposeSummary { get; set; }
        public List<string> SharedDataCategories { get; set; } = new();
        public List<Guid> ConnectedSystemIds { get; set; } = new();
        public string? PrimaryContactName { get; set; }
        public string? PrimaryContactEmail { get; set; }
        public string? WebhookUrl { get; set; }
        public bool IsWebhookActive { get; set; }
        public int TimeoutSeconds { get; set; }
        public DateTime CreatedAtUtc { get; set; }

        public List<RiskAssessmentResponseDto> RiskAssessments { get; set; } = new();
        public List<SubProcessorResponseDto> SubProcessors { get; set; } = new();
        public List<VendorContractResponseDto> Contracts { get; set; } = new();
        public List<VendorReviewResponseDto> Reviews { get; set; } = new();
        public List<VendorOffboardingResponseDto> Offboardings { get; set; } = new();
    }

    // 2. Vendor Risk Assessment
    public class QuestionnaireItemDto
    {
        [Required]
        public string QuestionCode { get; set; } = string.Empty;
        [Required]
        public string QuestionText { get; set; } = string.Empty;
        public string Category { get; set; } = "Security";
        public string Answer { get; set; } = string.Empty;
        [Range(1, 100)]
        public int Weight { get; set; } = 10;
        [Range(0, 100)]
        public int ItemRiskScore { get; set; }
        public string? Notes { get; set; }
    }

    public class EvidenceItemDto
    {
        [Required]
        public string Title { get; set; } = string.Empty;
        [Required]
        public string DocumentUrl { get; set; } = string.Empty;
        public string? CertificateType { get; set; }
    }

    public class SubmitVendorRiskAssessmentDto
    {
        [Required, MaxLength(150)]
        public string AssessmentTitle { get; set; } = string.Empty;

        [Required, MinLength(1)]
        public List<QuestionnaireItemDto> Questionnaire { get; set; } = new();

        public List<EvidenceItemDto> SupportingEvidence { get; set; } = new();
        public Guid? AssignedReviewerUserId { get; set; }
    }

    public class ReviewRiskAssessmentDto
    {
        [Required, MaxLength(40)]
        public string Decision { get; set; } = string.Empty; // Approved | Rejected | RemediationRequired

        [MaxLength(2000)]
        public string? ReviewerComments { get; set; }
    }

    public class RiskAssessmentResponseDto
    {
        public Guid VendorRiskAssessmentId { get; set; }
        public Guid DataProcessorId { get; set; }
        public string AssessmentTitle { get; set; } = string.Empty;
        public List<QuestionnaireItemDto> Questionnaire { get; set; } = new();
        public int RiskScore { get; set; }
        public string RiskLevel { get; set; } = string.Empty;
        public List<EvidenceItemDto> SupportingEvidence { get; set; } = new();
        public string Status { get; set; } = string.Empty;
        public Guid SubmittedByUserId { get; set; }
        public Guid? AssignedReviewerUserId { get; set; }
        public string? ReviewerComments { get; set; }
        public DateTime? ReviewedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    // 3. Sub-Processor
    public class CreateSubProcessorDto
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(250)]
        public string LegalName { get; set; } = string.Empty;

        [Required, MaxLength(50)]
        public string Country { get; set; } = "IN";

        public bool DataLeavesIndia { get; set; }

        [Required, MaxLength(500)]
        public string ServiceProvided { get; set; } = string.Empty;

        [Required, MaxLength(1000)]
        public string DataAccessDetails { get; set; } = string.Empty;
    }

    public class ReviewSubProcessorDto
    {
        [Required, MaxLength(40)]
        public string ApprovalStatus { get; set; } = string.Empty; // Approved | Rejected | Revoked

        [MaxLength(1000)]
        public string? ReviewNote { get; set; }
    }

    public class SubProcessorResponseDto
    {
        public Guid SubProcessorId { get; set; }
        public Guid ParentDataProcessorId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string LegalName { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public bool DataLeavesIndia { get; set; }
        public string ServiceProvided { get; set; } = string.Empty;
        public string DataAccessDetails { get; set; } = string.Empty;
        public string ApprovalStatus { get; set; } = string.Empty;
        public string? ReviewHistoryJson { get; set; }
        public DateTime? LastReviewedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    // 4. Contract & DPA
    public class CreateVendorContractDto
    {
        [Required, MaxLength(100)]
        public string ContractNumber { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required, MaxLength(50)]
        public string ContractType { get; set; } = "DPA";

        public bool HasDpaExecuted { get; set; } = true;
        public DateTime EffectiveDateUtc { get; set; }
        public DateTime ExpiryDateUtc { get; set; }
        public bool AutoRenew { get; set; }
        public int RenewalNoticeDays { get; set; } = 30;
        public List<string> Obligations { get; set; } = new();

        [MaxLength(500)]
        public string? DocumentReferenceUrl { get; set; }
    }

    public class VendorContractResponseDto
    {
        public Guid VendorContractId { get; set; }
        public Guid DataProcessorId { get; set; }
        public string ContractNumber { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string ContractType { get; set; } = string.Empty;
        public bool HasDpaExecuted { get; set; }
        public DateTime EffectiveDateUtc { get; set; }
        public DateTime ExpiryDateUtc { get; set; }
        public int DaysUntilExpiry { get; set; }
        public bool AutoRenew { get; set; }
        public int RenewalNoticeDays { get; set; }
        public List<string> Obligations { get; set; } = new();
        public string? DocumentReferenceUrl { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? LastRenewalAlertSentAtUtc { get; set; }
    }

    // 5. Periodic Review
    public class ScheduleVendorReviewDto
    {
        [Required, MaxLength(50)]
        public string ReviewType { get; set; } = "Annual";

        public DateTime ScheduledDateUtc { get; set; }
        public Guid? ReviewerUserId { get; set; }
    }

    public class CompleteVendorReviewDto
    {
        [Required, MaxLength(40)]
        public string Outcome { get; set; } = string.Empty; // Pass | PassWithObservations | ActionRequired | Fail

        public List<string> TrackedIssues { get; set; } = new();

        [MaxLength(2000)]
        public string? SummaryNotes { get; set; }

        public DateTime? NextScheduledReviewDateUtc { get; set; }
    }

    public class VendorReviewResponseDto
    {
        public Guid VendorReviewId { get; set; }
        public Guid DataProcessorId { get; set; }
        public string ReviewType { get; set; } = string.Empty;
        public DateTime ScheduledDateUtc { get; set; }
        public DateTime? CompletedDateUtc { get; set; }
        public Guid? ReviewerUserId { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Outcome { get; set; }
        public List<string> TrackedIssues { get; set; } = new();
        public string? SummaryNotes { get; set; }
    }

    // 6. Offboarding
    public class InitiateVendorOffboardingDto
    {
        [Required, MaxLength(1000)]
        public string Reason { get; set; } = string.Empty;

        [MaxLength(40)]
        public string DataDispositionAction { get; set; } = "Deleted";
    }

    public class CompleteVendorOffboardingDto
    {
        public bool ApiKeysAndWebhooksRevoked { get; set; }
        public bool SystemAccessClosed { get; set; }

        [MaxLength(500)]
        public string? DeletionEvidenceUrl { get; set; }

        [MaxLength(128)]
        public string? DeletionCertificateSha256 { get; set; }

        [MaxLength(2000)]
        public string? ClosureNotes { get; set; }
    }

    public class VendorOffboardingResponseDto
    {
        public Guid VendorOffboardingId { get; set; }
        public Guid DataProcessorId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public Guid InitiatedByUserId { get; set; }
        public string Status { get; set; } = string.Empty;
        public bool ApiKeysAndWebhooksRevoked { get; set; }
        public bool SystemAccessClosed { get; set; }
        public DateTime? AccessClosedAtUtc { get; set; }
        public string DataDispositionAction { get; set; } = string.Empty;
        public string? DeletionEvidenceUrl { get; set; }
        public string? DeletionCertificateSha256 { get; set; }
        public DateTime? DataDeletionVerifiedAtUtc { get; set; }
        public Guid? VerifiedByUserId { get; set; }
        public string? ClosureNotes { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
    }
}