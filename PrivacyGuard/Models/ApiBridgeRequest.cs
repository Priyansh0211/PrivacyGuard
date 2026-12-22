using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// One erasure or DSAR request that Kavach sent to an API Bridge source (Kavach cannot reach that database itself).
    /// The source answers at once (200) or later through the signed results webhook (202 + callback).
    /// </summary>
    public class ApiBridgeRequest
    {
        /// <summary>Also the requestId the source sends back in its result.</summary>
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        [Required]
        public Guid ComplianceJobId { get; set; }

        [Required]
        public Guid ComplianceJobStepId { get; set; }

        public ApiBridgeRequestType RequestType { get; set; }

        public ApiBridgeRequestStatus Status { get; set; } = ApiBridgeRequestStatus.Sent;

        public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? AnsweredAtUtc { get; set; }

        public int AffectedRecords { get; set; }

        /// <summary>The source's own words (shortened). Never personal data.</summary>
        [MaxLength(1000)]
        public string? ResultMessage { get; set; }

        /// <summary>DSAR data that came by callback, encrypted, until the worker saves it to the DSAR export store.</summary>
        public string? EncryptedResultData { get; set; }
    }
}
