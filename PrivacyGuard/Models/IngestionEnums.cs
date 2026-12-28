namespace PrivacyGuard.Models
{
    /// <summary>Data kis raaste se aaya: Kavach ne khud database se padha (DirectDb), ya bahar ke system ne bheja (Webhook).</summary>
    public static class IngestionChannels
    {
        public const string DirectDb = "DirectDb";
        public const string Webhook = "Webhook";
        public const string CsvUpload = "CsvUpload";
    }

    /// <summary>Ingestion job ki haalat (staging database mein text ke roop mein save hoti hai).</summary>
    public static class IngestionJobStatus
    {
        public const string Running = "Running";
        public const string Completed = "Completed";
        public const string CompletedWithErrors = "CompletedWithErrors";
        public const string Failed = "Failed";
    }

    /// <summary>Result of putting one chunk in the staging database.</summary>
    public enum StagedChunkOutcome
    {
        Saved = 0,
        /// <summary>The same ChunkId was already staged (the sender retried after a lost answer).</summary>
        AlreadyStaged = 1
    }
}
