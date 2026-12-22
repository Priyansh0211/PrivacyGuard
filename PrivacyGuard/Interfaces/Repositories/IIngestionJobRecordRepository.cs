using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Summary of each ingestion job in the main database (IngestionJobRecords), so it shows in the audit trail.</summary>
    public interface IIngestionJobRecordRepository
    {
        Task<IngestionJobRecord?> GetByJobIdAsync(Guid jobId, CancellationToken cancellationToken);
        Task AddAsync(IngestionJobRecord record, CancellationToken cancellationToken);
        Task SaveChangesAsync(CancellationToken cancellationToken);
    }
}
