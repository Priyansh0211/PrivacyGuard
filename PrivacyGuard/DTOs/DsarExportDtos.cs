namespace PrivacyGuard.DTOs
{
    /// <summary>What exporting one source for a DSAR access request produced (ComplianceJobService updates the step).</summary>
    public sealed record DsarStepResult(bool Succeeded, bool Permanent, int Rows, string? Message);

    /// <summary>One mapped column in the export, with the personal-data field the DPO approved for it.</summary>
    public sealed record DsarColumnInfo(string Name, string? Field, string? Classification);

    /// <summary>The rows of one table (or one Kavach section) that belong to the person.</summary>
    public sealed class DsarTableExport
    {
        public string Title { get; set; } = string.Empty;
        public string? LookupKeyColumn { get; set; }
        public List<DsarColumnInfo> Columns { get; set; } = new();
        public List<Dictionary<string, string?>> Rows { get; set; } = new();
        public bool Truncated { get; set; }
    }

    /// <summary>Everything exported from one data source. Stored encrypted until it expires.</summary>
    public sealed class DsarSourceExport
    {
        public Guid DataSourceId { get; set; }
        public string SourceName { get; set; } = string.Empty;
        public string DbType { get; set; } = string.Empty;
        public int? MappingVersion { get; set; }
        public DateTime ExportedAtUtc { get; set; }
        public List<DsarTableExport> Tables { get; set; } = new();
        public List<string> Notes { get; set; } = new();
    }

    /// <summary>The ZIP handed to the DPO: README.txt, data.json and one CSV per table.</summary>
    public sealed record DsarExportFile(string FileName, byte[] Content);
}
