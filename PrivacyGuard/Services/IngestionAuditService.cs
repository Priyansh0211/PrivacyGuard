using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>Singleton (used by background workers): each call opens its own scope for the scoped repository.</summary>
    public sealed class IngestionAuditService : IIngestionAuditService
    {
        private readonly IServiceScopeFactory _scopeFactory;

        public IngestionAuditService(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task RecordStartedAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var records = scope.ServiceProvider.GetRequiredService<IIngestionJobRecordRepository>();

            await records.AddAsync(new IngestionJobRecord
            {
                JobId = job.JobId,
                OrganizationId = job.OrganizationId,
                OrgUnitId = job.OrgUnitId,
                SourceSystem = Truncate(job.SourceSystem, 100),
                Channel = job.Channel,
                Status = job.Status,
                CreatedAtUtc = job.CreatedAtUtc
            }, cancellationToken);
        }

        public async Task RecordFinishedAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var records = scope.ServiceProvider.GetRequiredService<IIngestionJobRecordRepository>();

            var record = await records.GetByJobIdAsync(job.JobId, cancellationToken);
            var isNew = record == null;
            record ??= new IngestionJobRecord
            {
                JobId = job.JobId,
                OrganizationId = job.OrganizationId,
                OrgUnitId = job.OrgUnitId,
                SourceSystem = Truncate(job.SourceSystem, 100),
                Channel = job.Channel,
                CreatedAtUtc = job.CreatedAtUtc
            };

            record.Status = job.Status;
            record.TotalReceived = job.TotalReceived;
            record.TotalInserted = job.TotalInserted;
            record.TotalUpdated = job.TotalUpdated;
            record.TotalFailed = job.TotalFailed;
            record.ErrorMessage = job.ErrorMessage == null ? null : Truncate(job.ErrorMessage, 500);
            record.CompletedAtUtc = job.CompletedAtUtc ?? DateTime.UtcNow;

            if (isNew) await records.AddAsync(record, cancellationToken);
            else await records.SaveChangesAsync(cancellationToken);
        }

        private static string Truncate(string value, int max) => value.Length <= max ? value : value.Substring(0, max);
    }
}
