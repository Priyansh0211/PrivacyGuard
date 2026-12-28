namespace PrivacyGuard.DTOs
{
    // Filters for one page of the audit trail. Empty values mean "any".
    public class AuditLogQuery
    {
        public string? Search { get; set; }
        public string? Action { get; set; }
        public string? Table { get; set; }
        public string? Outcome { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
    }

    // Totals and filter choices for the whole audit trail (not only the current page).
    public class AuditLogSummaryDto
    {
        public int Total { get; set; }
        public int Create { get; set; }
        public int Update { get; set; }
        public int Delete { get; set; }
        public int Failed { get; set; }
        public List<string> Tables { get; set; } = new();
        public List<string> Actions { get; set; } = new();
        public List<string> Outcomes { get; set; } = new();
    }

    // One (table, action, outcome) group with its count; the summary is built from these.
    public class AuditLogGroupRow
    {
        public string TableName { get; set; } = string.Empty;
        public string ActionType { get; set; } = string.Empty;
        public string Outcome { get; set; } = string.Empty;
        public int Count { get; set; }
    }
}
