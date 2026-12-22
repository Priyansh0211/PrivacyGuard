using PrivacyGuard.DTOs;

namespace PrivacyGuard.Models
{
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
}
