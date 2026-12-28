using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    // Builds the admin bell menu in one request, in place of loading five full lists in the browser every 30 seconds.
    public class AlertFeedService : IAlertFeedService
    {
        private readonly IAlertFeedRepository _repository;
        private readonly IRetentionPolicyService _retention;
        private readonly IErasureTaskService _erasureTasks;
        private readonly IIngestionJobService _imports;
        private readonly ILogger<AlertFeedService> _logger;

        // How far back the bell looks for failed imports.
        private static readonly TimeSpan ImportWindow = TimeSpan.FromDays(7);

        public AlertFeedService(IAlertFeedRepository repository, IRetentionPolicyService retention, IErasureTaskService erasureTasks,
            IIngestionJobService imports, ILogger<AlertFeedService> logger)
        {
            _repository = repository;
            _retention = retention;
            _erasureTasks = erasureTasks;
            _imports = imports;
            _logger = logger;
        }

        // scope: grievances, erasure tasks and imports follow the caller's branch, like their own pages.
        // Breaches, DPIAs and the retention queue are organisation-level and stay as on their pages.
        public async Task<AdminAlertFeedDto> GetAdminFeedAsync(Guid organizationId, ISet<string> permissions, int take, BranchScope scope,
            CancellationToken cancellationToken = default)
        {
            var count = Math.Clamp(take, 1, 50);
            var feed = new AdminAlertFeedDto();

            // One DbContext per request, so the reads run one after another.
            if (permissions.Contains("Grievances.View"))
                feed.Grievances = await _repository.GetOpenGrievancesAsync(organizationId, count, scope, cancellationToken);
            if (permissions.Contains("Breaches.View"))
                feed.Breaches = await _repository.GetOpenBreachesAsync(organizationId, count, cancellationToken);
            if (permissions.Contains("DPIA.View"))
                feed.Dpias = await _repository.GetDpiasAwaitingReviewAsync(organizationId, count, cancellationToken);

            if (permissions.Contains("RetentionPolicy.View"))
            {
                // The queue holds only people due within 7 days or overdue; overdue first.
                var queue = (await _retention.GetErasureQueueAsync(organizationId))
                    .OrderBy(q => q.Status == "Overdue" ? 0 : 1)
                    .ThenBy(q => q.DueDate)
                    .ToList();

                feed.Erasures = new AlertSectionDto
                {
                    OpenCount = queue.Count,
                    Items = queue.Take(count).Select(q => new AlertItemDto
                    {
                        Id = q.RecordId,
                        Title = q.ReferenceId,
                        Status = q.Status,
                        At = q.DueDate,
                        Reference = q.ReferenceId,
                        Policy = q.PolicyName,
                        Action = q.ActionType
                    }).ToList()
                };
            }

            if (permissions.Contains("ComplianceJob.View"))
            {
                var tasks = await _erasureTasks.ListAsync(organizationId, openOnly: true, 1, count, scope, cancellationToken);
                feed.ErasureTasks = new AlertSectionDto
                {
                    OpenCount = tasks.TotalCount,
                    Items = tasks.Items.Select(t => new AlertItemDto
                    {
                        Id = t.StepId,
                        Title = $"{t.DataSourceName}: {t.PrincipalReference ?? "person"}",
                        Status = t.Status,
                        At = t.DueAtUtc ?? t.CreatedAtUtc,
                        Reference = t.RequestReference ?? t.PrincipalReference
                    }).ToList()
                };
            }

            if (permissions.Contains("Ingestion.View"))
                feed.Imports = await GetImportProblemsAsync(organizationId, scope, count, cancellationToken);

            return feed;
        }

        private async Task<AlertSectionDto> GetImportProblemsAsync(Guid organizationId, BranchScope scope, int count,
            CancellationToken cancellationToken)
        {
            try
            {
                var (total, jobs) = await _imports.GetProblemJobsAsync(organizationId, scope, DateTime.UtcNow - ImportWindow, count, cancellationToken);
                return new AlertSectionDto
                {
                    OpenCount = total,
                    Items = jobs.Select(j => new AlertItemDto
                    {
                        Id = j.JobId,
                        Title = j.Status == IngestionJobStatus.Failed
                            ? $"{ImportName(j)}: import failed"
                            : $"{ImportName(j)}: {j.TotalFailed:N0} of {j.TotalReceived:N0} rows failed",
                        Status = j.Status,
                        At = j.CompletedAtUtc ?? j.CreatedAtUtc,
                        Reference = j.SourceDetail ?? j.SourceSystem,
                        Action = j.Status == IngestionJobStatus.Failed ? (j.ErrorMessage ?? "Start the import again") : "Review the failed rows"
                    }).ToList()
                };
            }
            catch (IngestionNotReadyException ex)
            {
                // The staging database is not ready: the rest of the bell still works.
                _logger.LogWarning("Import alerts skipped: {Reason}", ex.Message);
                return new AlertSectionDto();
            }
        }

        // The source name ("SIS (CSV)", "ERP students"), or the channel when there is none.
        private static string ImportName(IngestionJobInfo job) =>
            !string.IsNullOrWhiteSpace(job.SourceSystem) ? job.SourceSystem
            : job.Channel == IngestionChannels.CsvUpload ? "CSV upload" : job.Channel;
    }
}
