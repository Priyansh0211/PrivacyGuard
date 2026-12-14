using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public enum SyncRunStatus
    {
        Running = 0,
        Succeeded = 1,
        Failed = 2
    }

    public enum SyncTrigger
    {
        /// <summary>Started by the background worker.</summary>
        Scheduled = 0,
        /// <summary>Started by a person ("Sync now").</summary>
        Manual = 1
    }

    /// <summary>
    /// One run of the Step 5 sync for a data source: re-scan the tables, refresh column suggestions
    /// and compare the live schema with the approved mapping version. Holds counts only, never row data.
    /// </summary>
    public class SyncRun
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        [Required]
        public Guid DataSourceId { get; set; }

        public SyncTrigger Trigger { get; set; }

        /// <summary>Set when a person started the run.</summary>
        public Guid? TriggeredByUserId { get; set; }

        public SyncRunStatus Status { get; set; } = SyncRunStatus.Running;

        public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedAtUtc { get; set; }

        // ---- Table inventory (Step 2) ----
        public int TablesFound { get; set; }
        public int NewTables { get; set; }
        public int MissingTables { get; set; }
        public int FlaggedForReReview { get; set; }

        // ---- Column suggestions (Step 3) ----
        /// <summary>False when no table is in scope yet, so there was nothing to refresh.</summary>
        public bool SuggestionsRefreshed { get; set; }
        public int NewSuggestions { get; set; }

        // ---- Drift against the approved mapping version (Step 4) ----
        /// <summary>The approved version compared against; null when the source has none yet.</summary>
        public int? MappingVersionNumber { get; set; }
        public int NewFindings { get; set; }
        public int ResolvedFindings { get; set; }
        public int OpenBlocking { get; set; }
        public int OpenWarnings { get; set; }

        /// <summary>A short, safe reason (no host, user or SQL text) when the run failed.</summary>
        [MaxLength(500)]
        public string? ErrorMessage { get; set; }
    }
}
