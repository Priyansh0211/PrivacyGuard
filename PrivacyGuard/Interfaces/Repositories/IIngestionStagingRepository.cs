using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Chunks and their rows in the staging database (dbo.IngestionChunks, dbo.TempDataPrincipals).</summary>
    public interface IIngestionStagingRepository
    {
        /// <summary>
        /// Writes the chunk, its rows and the job counters in one transaction.
        /// Throws <see cref="Helpers.IngestionPermanentException"/> when the job is unknown or no longer running.
        /// </summary>
        Task<StagedChunkOutcome> SaveChunkAsync(IngestionChunk chunk, CancellationToken cancellationToken);

        /// <summary>Claims the oldest pending chunk (safe with several readers). Null when there is none.</summary>
        Task<IngestionChunkClaim?> ClaimNextChunkAsync(int maxAttempts, CancellationToken cancellationToken);

        Task<List<StagedRow>> ReadStagedRowsAsync(Guid chunkId, CancellationToken cancellationToken);

        /// <summary>Quarantines the failed rows, deletes the merged rows and the chunk, adds to the job counters.</summary>
        Task FinalizeChunkAsync(IngestionChunkClaim claim, List<(long TempId, string Message)> failures,
            int inserted, int updated, CancellationToken cancellationToken);

        /// <summary>Puts a claimed chunk back to pending, or marks it dead.</summary>
        Task ReleaseChunkAsync(Guid chunkId, bool dead, CancellationToken cancellationToken);

        /// <summary>Hands back stale claims, marks chunks that used every attempt as dead. Returns jobs that have a dead chunk.</summary>
        Task<List<Guid>> SweepStaleChunksAsync(int maxAttempts, DateTime staleBeforeUtc, CancellationToken cancellationToken);
    }
}
