using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    // Builds the admin bell menu in one request, in place of loading five full lists in the browser every 30 seconds.
    public class AlertFeedService : IAlertFeedService
    {
        private readonly IAlertFeedRepository _repository;
        private readonly IRetentionPolicyService _retention;
        private readonly IErasureTaskService _erasureTasks;

        public AlertFeedService(IAlertFeedRepository repository, IRetentionPolicyService retention, IErasureTaskService erasureTasks)
        {
            _repository = repository;
            _retention = retention;
            _erasureTasks = erasureTasks;
        }

        public async Task<AdminAlertFeedDto> GetAdminFeedAsync(Guid organizationId, ISet<string> permissions, int take, CancellationToken cancellationToken = default)
        {
            var count = Math.Clamp(take, 1, 50);
            var feed = new AdminAlertFeedDto();

            // One DbContext per request, so the reads run one after another.
            if (permissions.Contains("Grievances.View"))
                feed.Grievances = await _repository.GetOpenGrievancesAsync(organizationId, count, cancellationToken);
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
                var tasks = await _erasureTasks.ListAsync(organizationId, openOnly: true, 1, count, cancellationToken);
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

            return feed;
        }
    }
}
