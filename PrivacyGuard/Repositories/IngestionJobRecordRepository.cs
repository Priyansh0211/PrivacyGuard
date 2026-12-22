using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public sealed class IngestionJobRecordRepository : IIngestionJobRecordRepository
    {
        private readonly ApplicationDbContext _context;

        public IngestionJobRecordRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public Task<IngestionJobRecord?> GetByJobIdAsync(Guid jobId, CancellationToken cancellationToken) =>
            _context.IngestionJobRecords.FirstOrDefaultAsync(r => r.JobId == jobId, cancellationToken);

        public async Task AddAsync(IngestionJobRecord record, CancellationToken cancellationToken)
        {
            _context.IngestionJobRecords.Add(record);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken) => _context.SaveChangesAsync(cancellationToken);
    }
}
