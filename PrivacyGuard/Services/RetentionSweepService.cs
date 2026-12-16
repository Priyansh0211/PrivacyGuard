using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class RetentionSweepService : IRetentionSweepService
    {
        private const string CorrelationId = "retention-policy";

        private readonly IDataPrincipalRepository _principals;
        private readonly IPrincipalIdentityMapRepository _identityMaps;
        private readonly IDataSourceRepository _dataSources;
        private readonly IComplianceJobService _jobs;
        private readonly ILogger<RetentionSweepService> _logger;
        private readonly bool _enabled;
        private readonly bool _autoApprove;
        private readonly int _maxPerRun;

        public RetentionSweepService(
            IDataPrincipalRepository principals,
            IPrincipalIdentityMapRepository identityMaps,
            IDataSourceRepository dataSources,
            IComplianceJobService jobs,
            IConfiguration configuration,
            ILogger<RetentionSweepService> logger)
        {
            _principals = principals;
            _identityMaps = identityMaps;
            _dataSources = dataSources;
            _jobs = jobs;
            _logger = logger;
            _enabled = configuration.GetValue<bool?>("RetentionSweep:Enabled") ?? true;
            _autoApprove = configuration.GetValue<bool?>("RetentionSweep:AutoApprove") ?? false;
            _maxPerRun = Math.Clamp(configuration.GetValue<int?>("RetentionSweep:MaxPerRun") ?? 200, 1, 5000);
        }

        public async Task<RetentionSweepRunResult> QueueExternalSweepsAsync(Guid? organizationId, CancellationToken cancellationToken = default)
        {
            if (!_enabled)
                return new RetentionSweepRunResult(0, 0, 0, 0, 0);

            var candidates = await _principals.GetAnonymizedNeedingExternalSweepAsync(organizationId, _maxPerRun, cancellationToken);
            int created = 0, autoApproved = 0, blocked = 0, skipped = 0;
            var externalSourcesByOrg = new Dictionary<Guid, HashSet<Guid>>();

            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!externalSourcesByOrg.TryGetValue(candidate.OrganizationId, out var activeExternal))
                {
                    activeExternal = (await _dataSources.GetAllByOrganizationAsync(candidate.OrganizationId, null, cancellationToken))
                        .Where(d => d.DbType != DataSourceDbType.Internal)
                        .Select(d => d.Id)
                        .ToHashSet();
                    externalSourcesByOrg[candidate.OrganizationId] = activeExternal;
                }

                // Only the sources where this person is actually linked: elsewhere there is nothing to find.
                var targets = (await _identityMaps.GetByPrincipalAsync(candidate.DataPrincipalId, candidate.OrganizationId, cancellationToken))
                    .Select(m => m.DataSourceId)
                    .Where(activeExternal.Contains)
                    .Distinct()
                    .ToList();

                if (targets.Count == 0)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var job = await _jobs.CreateAndDryRunAsync(candidate.OrganizationId, new CreateComplianceJobRequest(
                        candidate.DataPrincipalId,
                        null,
                        ComplianceJobType.RetentionSweep,
                        $"retention-sweep:{candidate.DataPrincipalId:N}:{DateTime.UtcNow:yyyyMMdd}",
                        CorrelationId,
                        targets), requestedByUserId: null, cancellationToken);
                    created++;

                    if (job.Status == ComplianceJobStatus.Blocked)
                    {
                        blocked++;
                    }
                    else if (_autoApprove && job.Status == ComplianceJobStatus.AwaitingApproval)
                    {
                        await _jobs.ApproveByRetentionPolicyAsync(job.Id, candidate.OrganizationId, cancellationToken);
                        autoApproved++;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
                {
                    skipped++;
                    _logger.LogWarning(ex, "Could not create the retention sweep for principal {DataPrincipalId} (organization {OrganizationId}).",
                        candidate.DataPrincipalId, candidate.OrganizationId);
                }
            }

            if (candidates.Count > 0)
            {
                _logger.LogInformation(
                    "External retention sweep: {Checked} checked, {Created} jobs created ({AutoApproved} auto-approved, {Blocked} blocked), {Skipped} skipped.",
                    candidates.Count, created, autoApproved, blocked, skipped);
            }

            return new RetentionSweepRunResult(candidates.Count, created, autoApproved, blocked, skipped);
        }
    }
}
