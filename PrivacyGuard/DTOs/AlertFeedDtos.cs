namespace PrivacyGuard.DTOs
{
    // The bell menu for admins: only the open items of each kind, newest or most urgent first.
    // A section the caller may not see is left null.
    public class AdminAlertFeedDto
    {
        public AlertSectionDto? Grievances { get; set; }
        public AlertSectionDto? Breaches { get; set; }
        public AlertSectionDto? Dpias { get; set; }
        public AlertSectionDto? Erasures { get; set; }
        // Erasure tasks waiting for a system owner (Direct DB sources).
        public AlertSectionDto? ErasureTasks { get; set; }
        // Imports (CSV upload, Direct DB, webhook) of the last 7 days that failed or have failed rows.
        public AlertSectionDto? Imports { get; set; }
    }

    // OpenCount is the full number of open items; Items holds at most the requested number.
    public class AlertSectionDto
    {
        public int OpenCount { get; set; }
        public List<AlertItemDto> Items { get; set; } = new();
    }

    public class AlertItemDto
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime? At { get; set; }
        public string? Reference { get; set; }
        public string? Policy { get; set; }
        public string? Action { get; set; }
    }
}
