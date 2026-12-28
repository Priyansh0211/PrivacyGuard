using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using PrivacyGuard.Connectors;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Helpers;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Services
{
    public class ComplianceJobService : IComplianceJobService
    {
        private static readonly TimeSpan[] BackoffSchedule =
        {
            TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10),
            TimeSpan.FromHours(1), TimeSpan.FromHours(6)
        };
        private readonly ILogger<ComplianceJobService> _logger;
        private readonly int _maxAttempts;
        private readonly TimeSpan _leaseDuration;
        private readonly IComplianceJobRepository _jobRepository;
        private readonly ILegalHoldService _legalHoldService;
        private readonly IDataSourceRepository _dataSources;
        private readonly ISchemaFieldMappingRepository _mappingRepository;
        private readonly IPrincipalIdentityMapService _identityMaps;
        private readonly IDsarExportService _dsarExport;
        private readonly IMappingVersionService _mappingVersions;
        private readonly IErasureGateService _erasureGate;
        private readonly IErasureTaskService _erasureTasks;
        private readonly ISourceConnectorFactory _connectors;
        private readonly IIdentityLinkingService _identityLinking;
        private readonly IDataPrincipalRepository _principals;
        private readonly bool _checkIdentityDuringDryRun;

        private readonly IApiBridgeService _apiBridge;
        private readonly IPrivacyRequestRepository _privacyRequests;
        private readonly TimeSpan _apiBridgePoll;

        public ComplianceJobService(IComplianceJobRepository jobRepository,ILegalHoldService legalHoldService,
            IDataSourceRepository dataSources, ISchemaFieldMappingRepository mappingRepository, IPrincipalIdentityMapService identityMaps,
            IDsarExportService dsarExport,
            IConfiguration configuration, ILogger<ComplianceJobService> logger,
            IMappingVersionService mappingVersions, IErasureGateService erasureGate,
            IErasureTaskService erasureTasks, ISourceConnectorFactory connectors, IIdentityLinkingService identityLinking,
            IDataPrincipalRepository principals, IApiBridgeService apiBridge, IPrivacyRequestRepository privacyRequests)
        {
            _privacyRequests = privacyRequests;
            _principals = principals;
            _apiBridge = apiBridge;
            _apiBridgePoll = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue<int?>("ApiBridge:PollMinutes") ?? 15, 1, 1440));
            _identityLinking = identityLinking;
            _checkIdentityDuringDryRun = configuration.GetValue<bool?>("IdentityLinking:CheckDuringDryRun") ?? true;
            _erasureTasks = erasureTasks;
            _connectors = connectors;
            _erasureGate = erasureGate;
            _mappingVersions = mappingVersions;
            _jobRepository = jobRepository;
            _legalHoldService = legalHoldService;
            _dataSources = dataSources;
            _mappingRepository = mappingRepository;
            _identityMaps = identityMaps;
            _dsarExport = dsarExport;
            _logger = logger;
            _maxAttempts = Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:MaxAttempts") ?? 5, 1, 10);
            _leaseDuration = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:LeaseMinutes") ?? 10, 1, 60));
        }

        public async Task<ComplianceJobResponse> CreateAndDryRunAsync(Guid organizationId,CreateComplianceJobRequest request,
            Guid? requestedByUserId = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
                throw new ArgumentException("IdempotencyKey is required.");
            if (request.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep or ComplianceJobType.DsarExport))
                throw new InvalidOperationException(
                    $"Job type '{request.JobType}' is not supported yet. Only Erasure, RetentionSweep and DsarExport are available.");
            if (request.JobType == ComplianceJobType.DsarExport && !request.DataPrincipalId.HasValue)
                throw new ArgumentException("A DSAR export needs DataPrincipalId.");

            var existing = await _jobRepository.GetByIdempotencyKeyAsync(
                request.IdempotencyKey.Trim(), organizationId, cancellationToken);
            if (existing != null)
                return MapToResponse(existing);

            if (request.DataPrincipalId.HasValue)
            {
                var principalExists = await _principals.ExistsAsync(request.DataPrincipalId.Value, organizationId, cancellationToken);
                if (!principalExists)
                    throw new KeyNotFoundException("DataPrincipal not found in your organization.");
            }

            // A job started for a privacy request must be for that request's person, in this organisation.
            if (request.SourceRequestId.HasValue)
            {
                var source = await _privacyRequests.GetByIdAsync(request.SourceRequestId.Value, organizationId);
                if (source == null)
                    throw new KeyNotFoundException("Privacy request not found in your organization.");
                if (!request.DataPrincipalId.HasValue || source.DataPrincipalId != request.DataPrincipalId.Value)
                    throw new ArgumentException("The job must be for the same person as the privacy request.");
            }

            var dataSources = await _dataSources.GetAllByOrganizationAsync(organizationId, null, cancellationToken);

            if (request.TargetDataSourceIds is { Count: > 0 })
            {
                dataSources = dataSources.Where(d => request.TargetDataSourceIds.Contains(d.Id)).ToList();
            }

            if (dataSources.Count == 0)
                throw new InvalidOperationException("No active target data sources found for the job.");

            var mappings = await _mappingRepository.GetActiveByOrganizationAsync(organizationId, excludeExempt: false, cancellationToken);

            var steps = new List<ComplianceJobStep>();
            var dryRunDetails = new List<object>();
            var anyBlockedByLegalHold = false;
            var anyBlockedByMapping = false;
            DataPrincipal? principalForIdentity = null;

            foreach (var ds in dataSources)
            {
                // API Bridge: Kavach has no columns or mapping here. The source system erases / exports by the person's key.
                if (ds.ConnectionMode == ConnectorModes.ApiBridge)
                {
                    var bridgeHold = request.DataPrincipalId.HasValue
                                     && request.JobType is ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep
                                     && await _legalHoldService.IsPrincipalOnHoldAsync(request.DataPrincipalId.Value, organizationId, ds.Id, cancellationToken);
                    if (bridgeHold) anyBlockedByLegalHold = true;

                    string? bridgeBlock = null;
                    if (string.IsNullOrWhiteSpace(ds.ApiBridgeEndpointUrl) || string.IsNullOrWhiteSpace(ds.EncryptedApiBridgeSecret))
                    {
                        bridgeBlock = "Blocked: set the API Bridge endpoint and create its signing secret first.";
                        anyBlockedByMapping = true;
                    }

                    var keyCount = request.DataPrincipalId.HasValue
                        ? (await _identityMaps.GetExternalKeysAsync(organizationId, request.DataPrincipalId.Value, ds.Id, cancellationToken)).Count
                        : 0;

                    steps.Add(new ComplianceJobStep
                    {
                        OrganizationId = organizationId,
                        DataSourceId = ds.Id,
                        Status = bridgeHold || bridgeBlock != null ? ComplianceStepStatus.Blocked : ComplianceStepStatus.Pending,
                        EstimatedRows = keyCount,
                        ErrorSanitized = bridgeHold ? "Blocked due to active legal hold." : bridgeBlock
                    });
                    dryRunDetails.Add(new
                    {
                        dataSourceId = ds.Id,
                        sourceName = ds.SourceName,
                        connectionMode = ds.ConnectionMode,
                        onLegalHold = bridgeHold,
                        blockedReason = bridgeHold ? "Active legal hold." : bridgeBlock,
                        linkedKeys = keyCount,
                        note = keyCount == 0
                            ? "The person has no key in this source: nothing will be sent there."
                            : "Kavach will send a signed request with the person's key; the source system does the work and reports back."
                    });
                    continue;
                }

                // Step 4: external sources are planned on the DPO-approved mapping version, not on live mappings.
                List<SchemaFieldMapping> dsMappings;
                Guid? mappingVersionId = null;
                int? mappingVersionNumber = null;
                string? mappingGateMessage = null;
                ErasureGateResult? schemaGate = null;

                if (_mappingVersions.IsApprovalRequired(ds.DbType))
                {
                    var approvedSet = await _mappingVersions.GetApprovedMappingsAsync(organizationId, ds.Id, cancellationToken);
                    if (approvedSet == null)
                    {
                        dsMappings = new List<SchemaFieldMapping>();
                        mappingGateMessage = "Blocked: this data source has no DPO-approved mapping version. Submit the mappings for approval first.";
                        anyBlockedByMapping = true;
                    }
                    else
                    {
                        dsMappings = approvedSet.Mappings;
                        mappingVersionId = approvedSet.VersionId;
                        mappingVersionNumber = approvedSet.VersionNumber;

                        // Step 6: the approved version must still match the source's schema.
                        schemaGate = await _erasureGate.CheckAsync(organizationId, ds, approvedSet, cancellationToken);
                        if (!schemaGate.Allowed)
                        {
                            mappingGateMessage = schemaGate.BlockedReason;
                            anyBlockedByMapping = true;
                        }
                    }
                }
                else
                {
                    dsMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
                }

                // Step 9: a DSAR export shows every mapped column, also those exempt from erasure.
                var eligibleMappings = request.JobType == ComplianceJobType.DsarExport
                    ? dsMappings
                    : dsMappings.Where(m => !m.IsExemptFromErasure).ToList();
                var exemptCount = dsMappings.Count - eligibleMappings.Count;

                bool onHold = false;
                if (request.DataPrincipalId.HasValue
                    && request.JobType is ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep)
                {
                    onHold = await _legalHoldService.IsPrincipalOnHoldAsync(
                        request.DataPrincipalId.Value, organizationId, ds.Id, cancellationToken);
                }

                if (onHold)
                    anyBlockedByLegalHold = true;

                // Step 8: without an identity link the erasure on this source finds "nothing to erase" and completes
                // while the person's rows are still there. Search the approved Email/Phone columns first.
                IdentitySourceResult? identity = null;
                if (_checkIdentityDuringDryRun && request.DataPrincipalId.HasValue && !onHold && mappingGateMessage == null
                    && ds.DbType != DataSourceDbType.Internal && eligibleMappings.Count > 0)
                {
                    principalForIdentity ??= await _principals.GetWithIdentifiersAsync(
                                                 request.DataPrincipalId.Value, organizationId, cancellationToken)
                                             ?? throw new KeyNotFoundException("DataPrincipal not found in your organization.");

                    identity = await _identityLinking.DiscoverForSourceAsync(organizationId, principalForIdentity, ds, cancellationToken);
                    if (identity.Outcome == IdentityDiscoveryOutcome.UniqueMatch)
                    {
                        var key = identity.Candidates.First(c => !c.LinkedToAnotherPrincipal).MaskedKey;
                        mappingGateMessage = $"Blocked: this person is not linked to this source yet, but Kavach found a matching record (key {key}). Confirm the identity link, then create a new dry run.";
                        anyBlockedByMapping = true;
                    }
                    else if (identity.Outcome == IdentityDiscoveryOutcome.AmbiguousMatch)
                    {
                        var count = identity.Candidates.Count(c => !c.LinkedToAnotherPrincipal);
                        mappingGateMessage = $"Blocked: this person is not linked to this source yet, and Kavach found {count} possible records. Pick the right one (or link the key by hand), then create a new dry run.";
                        anyBlockedByMapping = true;
                    }
                }

                int estimatedRows = eligibleMappings.Count;

                steps.Add(new ComplianceJobStep
                {
                    OrganizationId = organizationId,
                    DataSourceId = ds.Id,
                    Status = onHold || mappingGateMessage != null ? ComplianceStepStatus.Blocked : ComplianceStepStatus.Pending,
                    MappingVersionId = mappingVersionId,
                    EstimatedRows = estimatedRows,
                    ErrorSanitized = onHold ? "Blocked due to active legal hold." : mappingGateMessage
                });

                dryRunDetails.Add(new
                {
                    dataSourceId = ds.Id,
                    sourceName = ds.SourceName,
                    onLegalHold = onHold,
                    mappingVersion = mappingVersionNumber,
                    blockedReason = onHold ? "Active legal hold." : mappingGateMessage,
                    identityCheck = identity == null ? null : new
                    {
                        outcome = identity.Outcome.ToString(),
                        existingKey = identity.ExistingMaskedKey,
                        candidates = identity.Candidates.Select(c => new { c.MaskedKey, c.MatchedIn, c.LinkedToAnotherPrincipal }).ToList(),
                        notes = identity.Notes
                    },
                    schemaCheck = schemaGate == null ? null : new
                    {
                        allowed = schemaGate.Allowed,
                        liveCheckRan = schemaGate.LiveCheckRan,
                        issues = schemaGate.Issues.Take(20).ToList(),
                        totalIssues = schemaGate.Issues.Count,
                        notes = schemaGate.Notes
                    },
                    eligibleColumns = eligibleMappings.Count,
                    exemptColumns = exemptCount,
                    estimatedRows,
                    note = request.JobType == ComplianceJobType.DsarExport
                        ? "Kavach reads the person's data (read-only) for the export."
                        : ds.DbType == DataSourceDbType.Internal
                            ? "Kavach anonymises its own copy of the person."
                            : "Kavach reads where the person's data is (read-only) and gives the system owner a task. Kavach does not change this database."
                });
            }

            var initialStatus = (anyBlockedByLegalHold || anyBlockedByMapping) && steps.All(s => s.Status == ComplianceStepStatus.Blocked)
                ? ComplianceJobStatus.Blocked
                : ComplianceJobStatus.AwaitingApproval;

            var job = new ComplianceJob
            {
                OrganizationId = organizationId,
                DataPrincipalId = request.DataPrincipalId,
                SourceRequestId = request.SourceRequestId,
                JobType = request.JobType,
                Status = initialStatus,
                DryRunSummaryJson = JsonSerializer.Serialize(new
                {
                    evaluatedAtUtc = DateTime.UtcNow,
                    dataPrincipalId = request.DataPrincipalId,
                    sources = dryRunDetails
                }),
                CorrelationId = request.CorrelationId,
                IdempotencyKey = request.IdempotencyKey.Trim(),
                RequestedByUserId = requestedByUserId,
                CreatedAtUtc = DateTime.UtcNow,
                CompletedAtUtc = initialStatus == ComplianceJobStatus.Blocked ? DateTime.UtcNow : null,
                Steps = steps
            };

            var created = await _jobRepository.CreateAsync(job, cancellationToken);
            return MapToResponse(created);
        }

        public async Task<ComplianceJobResponse?> ApproveAndQueueAsync(Guid jobId,Guid organizationId,Guid approvedByUserId,
            CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            if (job.Status == ComplianceJobStatus.Blocked)
                throw new InvalidOperationException("Cannot approve a blocked job (active legal hold, no approved mapping version, or schema drift). See the step messages.");

            if (job.Status is ComplianceJobStatus.Completed or ComplianceJobStatus.Cancelled)
                return MapToResponse(job);

            // Do aankhon ka niyam: jisne job banaya wo khud approve nahi karega, chahe uske paas approval permission ho
            if (job.RequestedByUserId.HasValue && job.RequestedByUserId.Value == approvedByUserId)
                throw new InvalidOperationException(
                    "You created this job, so you cannot approve it. Another user with the ComplianceJob.Approve permission must approve it.");

            job.ApprovedByUserId = approvedByUserId;
            job.ApprovedAtUtc = DateTime.UtcNow;
            job.Status = ComplianceJobStatus.Queued;
            job.NextAttemptAtUtc = DateTime.UtcNow;

            var updated = await _jobRepository.UpdateAsync(job, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<ComplianceJobResponse?> ApproveByRetentionPolicyAsync(Guid jobId, Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            // Only retention sweeps, and only straight after their dry run.
            if (job.JobType != ComplianceJobType.RetentionSweep || job.Status != ComplianceJobStatus.AwaitingApproval)
                return MapToResponse(job);

            job.ApprovedByUserId = null;
            job.ApprovedAtUtc = DateTime.UtcNow;
            job.Status = ComplianceJobStatus.Queued;
            job.NextAttemptAtUtc = DateTime.UtcNow;

            var updated = await _jobRepository.UpdateAsync(job, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<ComplianceJobResponse?> CancelAsync(Guid jobId,Guid organizationId,CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            if (job.Status == ComplianceJobStatus.Completed)
                throw new InvalidOperationException("Completed jobs cannot be cancelled.");

            job.Status = ComplianceJobStatus.Cancelled;
            job.LockedBy = null;
            job.LockedUntilUtc = null;
            job.CompletedAtUtc = DateTime.UtcNow;

            var updated = await _jobRepository.UpdateAsync(job, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<ComplianceJobResponse?> GetByIdAsync(Guid jobId,Guid organizationId,CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            return job == null ? null : MapToResponse(job);
        }

        public async Task<List<ComplianceJobResponse>> GetByOrganizationAsync(Guid organizationId, BranchScope scope, ComplianceJobStatus? status = null, CancellationToken cancellationToken = default)
        {
            var list = await _jobRepository.GetByOrganizationAsync(organizationId, scope, status, cancellationToken);
            return list.Select(MapToResponse).ToList();
        }

        public async Task<PagedResult<ComplianceJobResponse>> GetPageByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status,
            string? search,
            int? page,
            int? pageSize,
            BranchScope scope,
            CancellationToken cancellationToken = default)
        {
            var (p, s) = Paging.Normalize(page, pageSize, defaultPageSize: 20, maxPageSize: 100);
            var (rows, total) = await _jobRepository.GetPageByOrganizationAsync(organizationId, status, search, p, s, scope, cancellationToken);
            return new PagedResult<ComplianceJobResponse> { Items = rows.Select(MapToResponse).ToList(), TotalCount = total, Page = p, PageSize = s };
        }

        public async Task<int> ProcessDueJobsAsync(string workerId,int batchSize = 10,CancellationToken cancellationToken = default,Guid? organizationId = null)
        {
            int processed = 0;

            // Ek job claim karo, chalao, fir agla: lease sirf chal rahe job ka rehta hai
            for (int i = 0; i < batchSize; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var job = await _jobRepository.ClaimNextJobAsync(
                    workerId, _leaseDuration, DateTime.UtcNow, organizationId, cancellationToken);

                if (job == null) break;

                await ExecuteClaimedJobAsync(job, workerId, cancellationToken);
                processed++;
            }
            return processed;
        }

        private async Task ExecuteClaimedJobAsync(ComplianceJob job, string workerId, CancellationToken cancellationToken)
        {
            try
            {
                // Safety: sirf in teen job types ko chalao. DsarExport neeche alag raaste se jaata hai, erasure SQL tak kabhi nahi.
                var isDsarExport = job.JobType == ComplianceJobType.DsarExport;
                if (job.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep or ComplianceJobType.DsarExport))
                {
                    foreach (var s in job.Steps.Where(s => s.Status != ComplianceStepStatus.Completed))
                    {
                        s.Status = ComplianceStepStatus.Failed;
                        s.ErrorSanitized = $"Job type '{job.JobType}' is not supported yet.";
                        await _jobRepository.UpdateStepAsync(s, cancellationToken);
                    }

                    await _jobRepository.CompleteAttemptAsync(
                        job.Id, workerId, ComplianceJobStatus.Failed, null, DateTime.UtcNow, CancellationToken.None);
                    return;
                }

                var mappings = await _mappingRepository.GetActiveByOrganizationAsync(job.OrganizationId, excludeExempt: !isDsarExport, cancellationToken);

                foreach (var step in job.Steps)
                {
                    // AwaitingAction: the owner's task is out; only "Done" on the task moves it on.
                    if (step.Status is ComplianceStepStatus.Completed or ComplianceStepStatus.Blocked or ComplianceStepStatus.AwaitingAction)
                        continue;

                    // Permanent failure wale step ko baar-baar mat chalao. Admin config theek karke manual retry kare.
                    if (IsPermanentFailure(step))
                        continue;

                    // Heartbeat: false ka matlab job cancel hua ya lease kho gaya. Ruk jao, job ki state mat chhedo.
                    var stillOwner = await _jobRepository.TryExtendLeaseAsync(
                        job.Id, workerId, DateTime.UtcNow.Add(_leaseDuration), cancellationToken);
                    if (!stillOwner)
                    {
                        _logger.LogWarning("Compliance job {JobId} lost its lease or was cancelled; stopping.", job.Id);
                        return;
                    }

                    step.Status = ComplianceStepStatus.Running;
                    step.LastAttemptAtUtc = DateTime.UtcNow;

                    if (job.DataPrincipalId.HasValue
                        && job.JobType is ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep)
                    {
                        var holdActive = await _legalHoldService.IsPrincipalOnHoldAsync(
                            job.DataPrincipalId.Value, job.OrganizationId, step.DataSourceId, cancellationToken);

                        if (holdActive)
                        {
                            step.Status = ComplianceStepStatus.Blocked;
                            step.ErrorSanitized = "Blocked during execution due to active legal hold.";
                            await _jobRepository.UpdateStepAsync(step, cancellationToken);
                            continue;
                        }
                    }

                    // Inactive source = null here, which gives the same "inactive or missing" failure below.
                    var ds = step.DataSource ?? await _dataSources.FindActiveAsync(
                        step.DataSourceId, job.OrganizationId, tracking: false, cancellationToken);

                    if (ds == null || !ds.IsActive)
                    {
                        step.Status = ComplianceStepStatus.Failed;
                        step.ErrorSanitized = "Target data source is inactive or missing.";
                        step.RetryCount += 1;
                        await _jobRepository.UpdateStepAsync(step, cancellationToken);
                        continue;
                    }

                    if (ds.ConnectionMode == ConnectorModes.ApiBridge)
                    {
                        await RunApiBridgeStepAsync(job, step, ds, cancellationToken);
                        continue;
                    }

                    // Step 4: run on the approved mapping version the dry run was planned on. If a newer version
                    // was approved since, stop and ask for a new dry run, so the DPO's latest decision
                    // (for example a new retention exemption) is never skipped.
                    List<SchemaFieldMapping> stepMappings;
                    var keepMappings = new List<SchemaFieldMapping>();
                    int? stepMappingVersion = null;
                    if (_mappingVersions.IsApprovalRequired(ds.DbType))
                    {
                        ApprovedMappingSet? approvedSet;
                        try
                        {
                            approvedSet = await _mappingVersions.GetApprovedMappingsAsync(job.OrganizationId, ds.Id, cancellationToken);
                        }
                        catch (InvalidOperationException ex)
                        {
                            await FailStepAsync(step, "[permanent] " + ex.Message, cancellationToken);
                            continue;
                        }

                        if (approvedSet == null || step.MappingVersionId != approvedSet.VersionId)
                        {
                            step.Status = ComplianceStepStatus.Blocked;
                            step.ErrorSanitized = approvedSet == null
                                ? "Blocked: this data source has no approved mapping version."
                                : $"Blocked: the approved mapping version changed after the dry run (now v{approvedSet.VersionNumber}). Create a new dry run.";
                            await _jobRepository.UpdateStepAsync(step, cancellationToken);
                            continue;
                        }

                        stepMappingVersion = approvedSet.VersionNumber;
                        stepMappings = isDsarExport
                            ? approvedSet.Mappings
                            : approvedSet.Mappings.Where(m => !m.IsExemptFromErasure).ToList();
                        if (!isDsarExport)
                            keepMappings = approvedSet.Mappings.Where(m => m.IsExemptFromErasure).ToList();

                        // Step 6: check again right before touching the source. The schema may have changed
                        // since the dry run (a dropped column or renamed lookup key would make erasure miss data).
                        if (stepMappings.Count > 0)
                        {
                            var gate = await _erasureGate.CheckAsync(job.OrganizationId, ds, approvedSet, cancellationToken);
                            if (!gate.Allowed)
                            {
                                step.Status = ComplianceStepStatus.Blocked;
                                step.ErrorSanitized = gate.BlockedReason;
                                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                                continue;
                            }
                        }
                    }
                    else
                    {
                        stepMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
                    }

                    // Step 9: DSAR export reads and stores; it never reaches the erasure code below.
                    if (isDsarExport)
                    {
                        await RunDsarExportStepAsync(job, step, ds, stepMappings, stepMappingVersion, cancellationToken);
                        continue;
                    }

                    if (stepMappings.Count == 0)
                    {
                        step.Status = ComplianceStepStatus.Completed;
                        step.MatchedRows = 0;
                        step.AffectedRows = 0;
                        step.VerifiedZeroAfter = true;
                        step.CompletedAtUtc = DateTime.UtcNow;
                        await _jobRepository.UpdateStepAsync(step, cancellationToken);
                        continue;
                    }

                    if (ds.DbType == DataSourceDbType.Internal)
                    {
                        await ExecuteInternalPrincipalErasureAsync(job, step, stepMappings, cancellationToken);
                    }
                    else
                    {
                        // Kavach does not write to the organisation's database. It reads the person's values
                        // (read-only login) and gives the system owner a task; see ErasureTaskService.
                        if (!_connectors.Supports(ds.DbType) || ds.ConnectionMode != ConnectorModes.DirectTls)
                        {
                            await FailStepAsync(step,
                                $"[permanent] Erasure tasks for {ds.DbType} sources in mode '{ds.ConnectionMode}' are not available.",
                                cancellationToken);
                        }
                        else
                        {
                            await CreateErasureTaskAsync(job, step, ds, stepMappings, keepMappings, cancellationToken);
                        }
                    }
                }

                var (status, nextAttempt, completedAt) = DecideOutcome(job);
                var stillOurs = await _jobRepository.CompleteAttemptAsync(
                    job.Id, workerId, status, nextAttempt, completedAt, CancellationToken.None);

                if (stillOurs)
                    await UpdateSourceRequestAsync(job, status);

                // Waiting for an API Bridge source or for a system owner is not a failed attempt: give the attempt back.
                if ((status == ComplianceJobStatus.Queued && job.Steps.Any(s => s.Status == ComplianceStepStatus.WaitingForSource))
                    || status == ComplianceJobStatus.AwaitingAction)
                    await _jobRepository.UndoAttemptCountAsync(job.Id, CancellationToken.None);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // App band ho rahi hai: job turant doosre worker ke liye release karo
                await _jobRepository.CompleteAttemptAsync(
                    job.Id, workerId, ComplianceJobStatus.Queued, DateTime.UtcNow, null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Compliance job {JobId} failed unexpectedly on attempt {Attempt}.", job.Id, job.RetryCount);

                var now = DateTime.UtcNow;
                var willRetry = job.RetryCount < _maxAttempts;
                await _jobRepository.CompleteAttemptAsync(
                    job.Id, workerId,
                    willRetry ? ComplianceJobStatus.Queued : ComplianceJobStatus.Failed,
                    willRetry ? now.Add(BackoffFor(job.RetryCount)) : null,
                    willRetry ? null : now,
                    CancellationToken.None);
            }
            finally
            {
                _jobRepository.ClearTracking();
            }
        }
        // When a job started from a privacy request finishes, the request follows it:
        // Completed -> Fulfilled, PartiallyCompleted -> PartiallyFulfilled. Other results leave the request open.
        private async Task UpdateSourceRequestAsync(ComplianceJob job, ComplianceJobStatus status)
        {
            if (!job.SourceRequestId.HasValue
                || status is not (ComplianceJobStatus.Completed or ComplianceJobStatus.PartiallyCompleted))
                return;

            try
            {
                // The job and its steps are already saved; start clean so nothing old is saved twice.
                _jobRepository.ClearTracking();

                var request = await _privacyRequests.GetByIdAsync(job.SourceRequestId.Value, job.OrganizationId);
                if (request == null || request.Status is PrivacyRequestStatus.Fulfilled or PrivacyRequestStatus.Rejected
                        or PrivacyRequestStatus.Withdrawn or PrivacyRequestStatus.Expired)
                    return;

                var what = job.JobType == ComplianceJobType.DsarExport ? "Data export" : "Erasure";
                var now = DateTime.UtcNow;
                string note;
                if (status == ComplianceJobStatus.Completed)
                {
                    request.Status = PrivacyRequestStatus.Fulfilled;
                    request.ResolvedAt = now;
                    note = $"{what} completed by Kavach job {job.Id} on {now:yyyy-MM-dd HH:mm} UTC.";
                }
                else
                {
                    request.Status = PrivacyRequestStatus.PartiallyFulfilled;
                    note = $"{what} by Kavach job {job.Id} finished for some systems only. Open the job to see which.";
                }

                request.ResolutionRemarks = string.IsNullOrWhiteSpace(request.ResolutionRemarks)
                    ? note
                    : request.ResolutionRemarks.TrimEnd() + Environment.NewLine + note;

                _privacyRequests.Update(request);
                await _privacyRequests.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // The job result stands; the request can still be closed by hand.
                _logger.LogError(ex, "Compliance job {JobId} finished but its privacy request {RequestId} could not be updated.",
                    job.Id, job.SourceRequestId);
            }
        }

        public async Task<ComplianceJobResponse?> RetryAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            if (job.Status is not (ComplianceJobStatus.Failed or ComplianceJobStatus.PartiallyCompleted))
                throw new InvalidOperationException("Only Failed or PartiallyCompleted jobs can be retried.");

            if (job.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep or ComplianceJobType.DsarExport))
                throw new InvalidOperationException($"Job type '{job.JobType}' is not supported yet.");

            job.Status = ComplianceJobStatus.Queued;
            job.RetryCount = 0;
            job.NextAttemptAtUtc = DateTime.UtcNow;
            job.CompletedAtUtc = null;
            job.LockedBy = null;
            job.LockedUntilUtc = null;

            // Sirf fail hue steps dobara chalenge; Completed/Blocked steps wahi rehte hain
            foreach (var s in job.Steps.Where(s => s.Status == ComplianceStepStatus.Failed))
            {
                s.Status = ComplianceStepStatus.Pending;
                s.ErrorSanitized = null;
            }

            var updated = await _jobRepository.UpdateAsync(job, cancellationToken);
            return MapToResponse(updated);
        }
        private (ComplianceJobStatus Status, DateTime? NextAttemptAtUtc, DateTime? CompletedAtUtc) DecideOutcome(ComplianceJob job)
        {
            var steps = job.Steps;
            var now = DateTime.UtcNow;

            // Agar koi step active legal hold ki wajah se block hua hai
            if (steps.Any(s => s.Status == ComplianceStepStatus.Blocked))
            {
                return (ComplianceJobStatus.Blocked, null, null);
            }

            // API Bridge: a source system is still working. Look again later; its result webhook wakes the job sooner.
            if (steps.Any(s => s.Status == ComplianceStepStatus.WaitingForSource))
            {
                return (ComplianceJobStatus.Queued, now.Add(_apiBridgePoll), null);
            }

            // Direct DB: tasks are with the system owners. Not polled; "Done" on the last task queues the job again.
            if (steps.Any(s => s.Status == ComplianceStepStatus.AwaitingAction))
            {
                return (ComplianceJobStatus.AwaitingAction, null, null);
            }

            // Agar saare steps complete ho chuke hain
            if (steps.Count > 0 && steps.All(s => s.Status == ComplianceStepStatus.Completed))
            {
                return (ComplianceJobStatus.Completed, null, now);
            }

            // Sirf transient failures retry hote hain. Permanent (config ki galti) retry se theek nahi hoti.
            var anyRetryable = steps.Any(s => s.Status == ComplianceStepStatus.Failed && !IsPermanentFailure(s));
            if (anyRetryable && job.RetryCount < _maxAttempts)
                return (ComplianceJobStatus.Queued, now.Add(BackoffFor(job.RetryCount)), null);

            // Retry nahi: kuch complete hua to PartiallyCompleted, warna Failed (dead-letter)
            return steps.Any(s => s.Status == ComplianceStepStatus.Completed)
                ? (ComplianceJobStatus.PartiallyCompleted, null, now)
                : (ComplianceJobStatus.Failed, null, now);
        }
        private static TimeSpan BackoffFor(int attemptNumber)
        {
            var index = Math.Clamp(attemptNumber, 1, BackoffSchedule.Length) - 1;
            var baseDelay = BackoffSchedule[index];
            var jitterSeconds = Random.Shared.NextDouble() * 0.2 * baseDelay.TotalSeconds; // 0 se 20%
            return baseDelay + TimeSpan.FromSeconds(jitterSeconds);
        }
        private async Task ExecuteInternalPrincipalErasureAsync(ComplianceJob job,ComplianceJobStep step,List<SchemaFieldMapping> stepMappings,
            CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            var principal = job.DataPrincipalId.HasValue
                ? await _principals.GetForUpdateWithIdentifiersAsync(job.DataPrincipalId.Value, job.OrganizationId, cancellationToken)
                : null;

            if (principal == null)
            {
                step.Status = ComplianceStepStatus.Completed;
                step.MatchedRows = 0;
                step.AffectedRows = 0;
                step.VerifiedZeroAfter = false;
                step.ErrorSanitized = "No Kavach principal found for this job; nothing to erase.";
                step.CompletedAtUtc = now;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            step.MatchedRows = 1;
            step.AffectedRows = 0;

            // Retention aur DSAR wala hi anonymizer: password, identifiers, IsActive sab. Pehle se erased ho to chhodo.
            if (principal.AnonymizedAt == null)
            {
                DataPrincipalAnonymizer.Anonymize(principal, now);
                await _principals.SaveChangesAsync(cancellationToken);
                step.AffectedRows = 1;
            }

            // Asli verification: DB se dobara padho
            var verified = await _principals.IsAnonymizedAsync(principal.DataPrincipalId, cancellationToken);

            step.VerifiedZeroAfter = verified;
            step.CompletedAtUtc = now;
            if (verified)
            {
                step.Status = ComplianceStepStatus.Completed;
                step.ErrorSanitized = null;
            }
            else
            {
                step.Status = ComplianceStepStatus.Failed;
                step.RetryCount += 1;
                step.ErrorSanitized = "Verification failed: principal still appears active after anonymization.";
            }

            await _jobRepository.UpdateStepAsync(step, cancellationToken);
        }

        // Reads where the person's data is and hands the work to the system owner. Nothing is written to the source.
        private async Task CreateErasureTaskAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            List<SchemaFieldMapping> eraseMappings, List<SchemaFieldMapping> keepMappings, CancellationToken cancellationToken)
        {
            var built = await _erasureTasks.BuildAsync(job, ds, eraseMappings, keepMappings, cancellationToken);
            if (!built.Succeeded)
            {
                await FailStepAsync(step, (built.Permanent ? "[permanent] " : string.Empty) + built.Message, cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;
            step.MatchedRows = built.RowsFound;
            step.AffectedRows = 0;
            step.ManualTaskJson = ErasureTaskService.ToJson(built.Plan!);
            step.ManualTaskCreatedAtUtc ??= now;

            if (built.RowsFound == 0)
            {
                // Nothing of this person's is in the source: nothing for the owner to do.
                step.Status = ComplianceStepStatus.Completed;
                step.VerifiedZeroAfter = true;
                step.CompletedAtUtc = now;
                step.ErrorSanitized = built.Plan!.Notes.FirstOrDefault() ?? "No rows with values to erase were found.";
            }
            else
            {
                step.Status = ComplianceStepStatus.AwaitingAction;
                step.ErrorSanitized = $"Waiting for the system owner: {built.RowsFound} rows in {built.Plan!.Tables.Count} tables. Kavach does not change this database.";
            }

            await _jobRepository.UpdateStepAsync(step, cancellationToken);
        }

        private async Task RunDsarExportStepAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            List<SchemaFieldMapping> stepMappings, int? mappingVersion, CancellationToken cancellationToken)
        {
            var result = await _dsarExport.ExportStepAsync(job, step, ds, stepMappings, mappingVersion, cancellationToken);
            if (!result.Succeeded)
            {
                await FailStepAsync(step, (result.Permanent ? "[permanent] " : string.Empty) + result.Message, cancellationToken);
                return;
            }

            step.Status = ComplianceStepStatus.Completed;
            step.MatchedRows = result.Rows;   // rows exported
            step.AffectedRows = 0;            // nothing is changed in the source
            step.VerifiedZeroAfter = false;
            step.ErrorSanitized = result.Message is { Length: > 1000 } m ? m[..1000] : result.Message;
            step.CompletedAtUtc = DateTime.UtcNow;
            await _jobRepository.UpdateStepAsync(step, cancellationToken);
        }

        private async Task RunApiBridgeStepAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            CancellationToken cancellationToken)
        {
            var outcome = await _apiBridge.RunStepAsync(job, step, ds, cancellationToken);
            switch (outcome.State)
            {
                case ApiBridgeStepState.Completed:
                    step.Status = ComplianceStepStatus.Completed;
                    step.MatchedRows = outcome.AffectedRows;
                    step.AffectedRows = outcome.AffectedRows;
                    step.VerifiedZeroAfter = false; // Kavach cannot look into this database: the source system's word is the evidence
                    step.ErrorSanitized = outcome.Message;
                    step.CompletedAtUtc = DateTime.UtcNow;
                    await _jobRepository.UpdateStepAsync(step, cancellationToken);
                    break;

                case ApiBridgeStepState.Waiting:
                    step.Status = ComplianceStepStatus.WaitingForSource;
                    step.ErrorSanitized = outcome.Message;
                    await _jobRepository.UpdateStepAsync(step, cancellationToken);
                    break;

                default:
                    await FailStepAsync(step, outcome.Message ?? "API Bridge request failed.", cancellationToken);
                    break;
            }
        }

        private async Task FailStepAsync(ComplianceJobStep step, string message, CancellationToken cancellationToken)
        {
            step.Status = ComplianceStepStatus.Failed;
            step.VerifiedZeroAfter = false;
            step.RetryCount += 1;
            step.ErrorSanitized = message.Length > 1000 ? message[..1000] : message;
            await _jobRepository.UpdateStepAsync(step, cancellationToken);
        }

        private static bool IsPermanentFailure(ComplianceJobStep step) =>
            step.Status == ComplianceStepStatus.Failed
            && step.ErrorSanitized != null
            && step.ErrorSanitized.StartsWith("[permanent]", StringComparison.Ordinal);
        private static ComplianceJobResponse MapToResponse(ComplianceJob job)
        {
            return new ComplianceJobResponse(
                job.Id,
                job.OrganizationId,
                job.DataPrincipalId,
                job.SourceRequestId,
                job.JobType,
                job.Status,
                job.DryRunSummaryJson,
                job.ApprovedByUserId,
                job.ApprovedAtUtc,
                job.CorrelationId,
                job.IdempotencyKey,
                job.CreatedAtUtc,
                job.CompletedAtUtc,
                job.Steps.Select(s => new ComplianceJobStepResponse(
                    s.Id,
                    s.DataSourceId,
                    s.DataSource?.SourceName,
                    s.Status,
                    s.EstimatedRows,
                    s.MatchedRows,
                    s.AffectedRows,
                    s.VerifiedZeroAfter,
                    s.ErrorSanitized,
                    s.RetryCount,
                    s.LastAttemptAtUtc,
                    s.CompletedAtUtc,
                    s.ManualTaskDoneAtUtc,
                    s.ManualTaskNote)).ToList(),
                job.RequestedByUserId);
        }
    }
}