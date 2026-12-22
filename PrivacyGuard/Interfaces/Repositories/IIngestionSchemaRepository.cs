namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Prepares the staging database and checks that the main database has the ingestion tables.</summary>
    public interface IIngestionSchemaRepository
    {
        /// <summary>Opens the staging database, creating it when allowed and missing. Sets RECOVERY SIMPLE.</summary>
        Task EnsureStagingDatabaseAsync(CancellationToken cancellationToken);

        Task ApplyStagingSchemaAsync(CancellationToken cancellationToken);

        /// <summary>Crash recovery: chunks still "Processing" go back to Pending. Returns how many.</summary>
        Task<int> ResetProcessingChunksAsync(CancellationToken cancellationToken);

        /// <summary>True when the EF migration with the ingestion tables has been applied.</summary>
        Task<bool> IsMainDatabaseReadyAsync(CancellationToken cancellationToken);

        Task EnsureMainSequenceAsync(CancellationToken cancellationToken);
    }
}
