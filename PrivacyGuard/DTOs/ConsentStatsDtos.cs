namespace PrivacyGuard.DTOs
{
    // Consent numbers for the dashboard, counted in the database instead of sending every record to the browser.
    public class ConsentStatsDto
    {
        public int Total { get; set; }
        public int Active { get; set; }
        public int Withdrawn { get; set; }
        public int ExpiredOrDeclined { get; set; }
        public List<ConsentPurposeStatDto> Purposes { get; set; } = new();
        // How many purposes there are in all (Purposes may hold only the top few).
        public int PurposeCount { get; set; }
        public List<ConsentMonthStatDto> Months { get; set; } = new();
    }

    public class ConsentPurposeStatDto
    {
        public string Name { get; set; } = string.Empty;
        public int Total { get; set; }
        public int Allowed { get; set; }
    }

    // MonthStart is the first day of the month (UTC).
    public class ConsentMonthStatDto
    {
        public DateTime MonthStart { get; set; }
        public int Recorded { get; set; }
        public int StillActive { get; set; }
    }
}
