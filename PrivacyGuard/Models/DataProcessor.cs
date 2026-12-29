using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    // Data Processors & Third-Party Vendors (Unified Master Record)
    public class DataProcessor
    {
        [Key]
        public Guid DataProcessorId { get; set; }
        public Guid OrganizationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Processor { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Code { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Relationship { get; set; } = "Processor"; // Processor | JointController | Vendor

        [MaxLength(50)]
        public string Location { get; set; } = "IN";

        [MaxLength(250)]
        public string LegalName { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Country { get; set; } = "IN";

        public bool DataLeavesIndia { get; set; }

        // --- Webhook & Integration Settings (Existing) ---
        [MaxLength(500)]
        public string? WebhookUrl { get; set; }

        /// <summary>Encrypted or stored HMAC-SHA256 signing secret for X-Kavach-Signature</summary>
        [MaxLength(500)]
        public string? EncryptedWebhookSecret { get; set; }

        public bool IsWebhookActive { get; set; } = false;
        public int TimeoutSeconds { get; set; } = 10;

        // --- Vendor Governance & Registry Extensions ---
        [MaxLength(2000)]
        public string? ServiceDescription { get; set; }

        [MaxLength(1000)]
        public string? ProcessingPurposeSummary { get; set; }

        /// <summary>JSON array of DataCategoryIds or category names shared with this vendor</summary>
        public string? SharedDataCategoriesJson { get; set; }

        /// <summary>JSON array of connected DataSourceIds / DataInventoryIds</summary>
        public string? ConnectedSystemsJson { get; set; }

        [MaxLength(200)]
        public string? PrimaryContactName { get; set; }

        [MaxLength(200)]
        public string? PrimaryContactEmail { get; set; }

        public Guid? BusinessOwnerUserId { get; set; }

        [ForeignKey(nameof(BusinessOwnerUserId))]
        public User? BusinessOwner { get; set; }

        /// <summary>
        /// Lifecycle Status: Requested | DataAssessment | PrivacyQuestionnaire | RiskAssessment |
        /// LegalReview | Approved | Active | Suspended | Offboarding | Offboarded | Rejected
        /// </summary>
        [Required]
        [MaxLength(50)]
        public string LifecycleStatus { get; set; } = "Active"; // Default "Active" so existing processors stay active!

        [MaxLength(30)]
        public string CurrentRiskLevel { get; set; } = "Unassessed"; // Low | Medium | High | Critical | Unassessed

        public int? LatestRiskScore { get; set; }

        public DateTime? NextPeriodicReviewDateUtc { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        // Navigation collections for Vendor Governance
        public ICollection<VendorRiskAssessment> RiskAssessments { get; set; } = new List<VendorRiskAssessment>();
        public ICollection<SubProcessor> SubProcessors { get; set; } = new List<SubProcessor>();
        public ICollection<VendorContract> Contracts { get; set; } = new List<VendorContract>();
        public ICollection<VendorReview> Reviews { get; set; } = new List<VendorReview>();
        public ICollection<VendorOffboarding> Offboardings { get; set; } = new List<VendorOffboarding>();
    }
}