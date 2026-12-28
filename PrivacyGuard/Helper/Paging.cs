namespace PrivacyGuard.Helpers
{
    // Keeps page numbers and sizes inside safe limits, so one request cannot ask for a whole table.
    public static class Paging
    {
        public const int DefaultPageSize = 25;
        public const int MaxPageSize = 200;

        public static (int Page, int PageSize) Normalize(int? page, int? pageSize, int defaultPageSize = DefaultPageSize, int maxPageSize = MaxPageSize)
        {
            var p = page is > 0 ? page.Value : 1;
            var s = pageSize is > 0 ? pageSize.Value : defaultPageSize;
            return (p, Math.Min(s, maxPageSize));
        }

        public static int Skip(int page, int pageSize) => (page - 1) * pageSize;
    }
}
