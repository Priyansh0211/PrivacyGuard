using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Ingestion
{
    public interface IIngestionAuditRecorder
    {
        Task RecordStartedAsync(IngestionJobInfo job, CancellationToken cancellationToken);
        Task RecordFinishedAsync(IngestionJobInfo job, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Writes the job summary through EF so the existing hash-chained AuditLogs pick it up.
    /// Per-person rows are NOT audited one by one: at 1 crore rows that would be 1 crore audit rows.
    /// </summary>
    public sealed class IngestionAuditRecorder : IIngestionAuditRecorder
    {
        private readonly IServiceScopeFactory _scopeFactory;

        public IngestionAuditRecorder(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task RecordStartedAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditService>();

            db.IngestionJobRecords.Add(new IngestionJobRecord
            {
                JobId = job.JobId,
                OrganizationId = job.OrganizationId,
                OrgUnitId = job.OrgUnitId,
                SourceSystem = Truncate(job.SourceSystem, 100),
                Channel = job.Channel,
                Status = job.Status,
                CreatedAtUtc = job.CreatedAtUtc
            });
            await db.SaveChangesAsync(cancellationToken);
            await audit.RecordImportEventAsync(null, job.OrganizationId, "Started", job.JobId, new
            {
                job.SourceSystem,
                job.Channel,
                job.DataSourceId
            }, "Success", cancellationToken);
        }

        public async Task RecordFinishedAsync(IngestionJobInfo job, CancellationToken cancellationToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditService>();

            var record = await db.IngestionJobRecords.FirstOrDefaultAsync(r => r.JobId == job.JobId, cancellationToken);
            if (record == null)
            {
                record = new IngestionJobRecord
                {
                    JobId = job.JobId,
                    OrganizationId = job.OrganizationId,
                    OrgUnitId = job.OrgUnitId,
                    SourceSystem = Truncate(job.SourceSystem, 100),
                    Channel = job.Channel,
                    CreatedAtUtc = job.CreatedAtUtc
                };
                db.IngestionJobRecords.Add(record);
            }

            record.Status = job.Status;
            record.TotalReceived = job.TotalReceived;
            record.TotalInserted = job.TotalInserted;
            record.TotalUpdated = job.TotalUpdated;
            record.TotalFailed = job.TotalFailed;
            record.ErrorMessage = job.ErrorMessage == null ? null : Truncate(job.ErrorMessage, 500);
            record.CompletedAtUtc = job.CompletedAtUtc ?? DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            var action = job.Status switch
            {
                IngestionJobStatus.Completed => "Completed",
                IngestionJobStatus.CompletedWithErrors => "CompletedWithErrors",
                IngestionJobStatus.Failed => "Failed",
                _ => "CompletedWithErrors"
            };
            var outcome = action switch
            {
                "Completed" => "Success",
                "Failed" => "Failure",
                _ => "Partial"
            };
            await audit.RecordImportEventAsync(null, job.OrganizationId, action, job.JobId, new
            {
                job.SourceSystem,
                job.Channel,
                job.TotalReceived,
                job.TotalInserted,
                job.TotalUpdated,
                job.TotalFailed
            }, outcome, cancellationToken);
        }

        private static string Truncate(string value, int max) => value.Length <= max ? value : value.Substring(0, max);
    }
}
