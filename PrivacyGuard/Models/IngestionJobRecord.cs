using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PrivacyGuard.Models
{
    /// <summary>
    /// Permanent, audited summary of one ingestion job. The live counters stay in the staging database;
    /// this row is written when the job starts and again when it ends, so the hash-chained audit trail shows both.
    /// </summary>
    public class IngestionJobRecord
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public Guid JobId { get; set; }

        public Guid OrganizationId { get; set; }
        public Guid? OrgUnitId { get; set; }

        [Required, MaxLength(100)]
        public string SourceSystem { get; set; } = string.Empty;

        [Required, MaxLength(30)]
        public string Channel { get; set; } = string.Empty;

        [Required, MaxLength(30)]
        public string Status { get; set; } = "Running";

        public long TotalReceived { get; set; }
        public long TotalInserted { get; set; }
        public long TotalUpdated { get; set; }
        public long TotalFailed { get; set; }

        [MaxLength(500)]
        public string? ErrorMessage { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAtUtc { get; set; }
    }
}
