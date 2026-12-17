namespace PrivacyGuard.OnPremAgent
{
    public sealed class AgentOptions
    {
        public const string SectionName = "Agent";

        public string ServerUrl { get; set; } = string.Empty;
        public string WebhookPath { get; set; } = "/api/v1/webhooks/data-principals/batch";
        public string ProviderKey { get; set; } = string.Empty;
        public string SigningSecret { get; set; } = string.Empty;
        public string SourceSystem { get; set; } = "On-Prem Agent";

        /// <summary>SqlServer, MySql or PostgreSql.</summary>
        public string DbProvider { get; set; } = "SqlServer";
        public string ConnectionString { get; set; } = string.Empty;
        public string Schema { get; set; } = "dbo";
        public string Table { get; set; } = string.Empty;

        /// <summary>Whole-number column that only grows (identity / auto-increment). It is the watermark.</summary>
        public string KeyColumn { get; set; } = string.Empty;

        /// <summary>Kavach field name -> column in the local table. Leave a field out (or null) when the table has no such column.</summary>
        public Dictionary<string, string?> Columns { get; set; } = new();

        public int BatchSize { get; set; } = 5000;
        public int IdleSeconds { get; set; } = 300;
        public string CheckpointPath { get; set; } = "checkpoint.json";

        public void Validate()
        {
            if (!Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("Agent:ServerUrl must be an https:// address.");
            if (string.IsNullOrWhiteSpace(ProviderKey) || string.IsNullOrWhiteSpace(SigningSecret))
                throw new InvalidOperationException("Agent:ProviderKey and Agent:SigningSecret are required.");
            if (string.IsNullOrWhiteSpace(ConnectionString) || ConnectionString.StartsWith("SET-THIS", StringComparison.Ordinal))
                throw new InvalidOperationException("Agent:ConnectionString is not set.");
            if (string.IsNullOrWhiteSpace(Table) || string.IsNullOrWhiteSpace(KeyColumn))
                throw new InvalidOperationException("Agent:Table and Agent:KeyColumn are required.");
            if (BatchSize < 1 || BatchSize > 10000)
                throw new InvalidOperationException("Agent:BatchSize must be between 1 and 10000.");
        }
    }
}
