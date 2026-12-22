using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>Writes the start and the end of every ingestion job to IngestionJobRecords (main database, audited).</summary>
    public interface IIngestionAuditService
    {
        Task RecordStartedAsync(IngestionJobInfo job, CancellationToken cancellationToken);
        Task RecordFinishedAsync(IngestionJobInfo job, CancellationToken cancellationToken);
    }
}
