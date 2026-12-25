namespace PrivacyGuard.Helpers
{
    /// <summary>Settings for the high-volume ingestion pipeline (appsettings section "Ingestion").</summary>
    public sealed class IngestionOptions
    {
        public const string SectionName = "Ingestion";

        public bool Enabled { get; set; } = true;

        /// <summary>Null = same server/login as DefaultConnection, database = StagingDatabaseName.</summary>
        public string? StagingConnectionString { get; set; }

        public string StagingDatabaseName { get; set; } = "PrivacyGuard_Staging";

        /// <summary>When true the app creates the staging database and tables itself (needs CREATE DATABASE right).</summary>
        public bool AutoCreateStagingDatabase { get; set; } = true;

        public int ChunkSize { get; set; } = 5000;

        /// <summary>Max chunks waiting in RAM (5 x 5000 rows). Senders wait when it is full (backpressure).</summary>
        public int ChannelCapacity { get; set; } = 5;

        public int MaxWebhookRecords { get; set; } = 10000;

        /// <summary>A webhook request signed longer ago than this (or this far in the future) is refused (replay protection).</summary>
        public int WebhookMaxClockSkewSeconds { get; set; } = 300;

        public int PersistTimeoutSeconds { get; set; } = 60;

        public int ReaderIdleDelayMs { get; set; } = 1000;

        /// <summary>A chunk claimed longer ago than this (reader died) is handed back to the queue.</summary>
        public int StaleClaimMinutes { get; set; } = 15;

        public int MaxChunkAttempts { get; set; } = 5;

        /// <summary>Startup recovery: every chunk still "Processing" goes back to Pending (single-instance deployments).</summary>
        public bool ResetProcessingOnStartup { get; set; } = true;
    }
}
