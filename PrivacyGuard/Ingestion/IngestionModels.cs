namespace PrivacyGuard.Ingestion
{
    public static class IngestionChannels
    {
        public const string DirectDb = "DirectDb";
        public const string Webhook = "Webhook";
        public const string OnPremAgent = "OnPremAgent";
    }

    public static class IngestionJobStatus
    {
        public const string Running = "Running";
        public const string Completed = "Completed";
        public const string CompletedWithErrors = "CompletedWithErrors";
        public const string Failed = "Failed";
    }

    /// <summary>One person as sent by a source. Everything is text here; the reader validates it.</summary>
    public sealed class IngestionRow
    {
        public string? ExternalReferenceId { get; set; }
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? ConsumerNo { get; set; }
        public string? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    /// <summary>Up to ChunkSize rows of one job. Moves through the RAM channel to the staging database.</summary>
    public sealed class IngestionChunk
    {
        private readonly TaskCompletionSource _persisted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Guid JobId { get; init; }
        public Guid ChunkId { get; init; }
        public Guid OrganizationId { get; init; }
        public Guid? OrgUnitId { get; init; }
        public IReadOnlyList<IngestionRow> Rows { get; init; } = Array.Empty<IngestionRow>();

        /// <summary>Saved together with the rows, so a restart resumes after the last durable chunk (Direct DB).</summary>
        public string? Checkpoint { get; init; }

        /// <summary>Completes only when the rows are safely on disk in the staging database.</summary>
        public Task PersistedTask => _persisted.Task;

        internal void MarkPersisted() => _persisted.TrySetResult();
        internal void MarkFailed(Exception ex) => _persisted.TrySetException(ex);
    }

    public sealed class IngestionJobInfo
    {
        public Guid JobId { get; set; }
        public Guid OrganizationId { get; set; }
        public Guid? OrgUnitId { get; set; }
        public string SourceSystem { get; set; } = string.Empty;
        public string Channel { get; set; } = string.Empty;
        public Guid? DataSourceId { get; set; }
        public string? SourceDetail { get; set; }
        public long TotalReceived { get; set; }
        public long TotalInserted { get; set; }
        public long TotalUpdated { get; set; }
        public long TotalFailed { get; set; }
        public bool AllChunksReceived { get; set; }
        public string? Checkpoint { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public sealed class IngestionFailureRow
    {
        public long TempId { get; set; }
        public string? ExternalReferenceId { get; set; }
        public string? MaskedEmail { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>The pipeline cannot take data right now (disabled, or database not prepared). Maps to HTTP 503.</summary>
    public sealed class IngestionNotReadyException : Exception
    {
        public IngestionNotReadyException(string message) : base(message) { }
    }

    /// <summary>Retrying cannot help (unknown job, bad data shape).</summary>
    public sealed class IngestionPermanentException : Exception
    {
        public IngestionPermanentException(string message) : base(message) { }
    }
}
