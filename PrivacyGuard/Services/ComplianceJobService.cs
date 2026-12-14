using System.Data;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PrivacyGuard.Connectors;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Services
{
    public class ComplianceJobService : IComplianceJobService
    {
        private const string ConnProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";
        private const string KeyProtectorPurpose = "Kavach.PrincipalIdentityMap.ExternalKey.v1";
        private static readonly Regex SqlIdentRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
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
        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _connProtector;
        private readonly IDataProtector _keyProtector;
        private readonly byte[] _hmacKeyBytes;
        private readonly int _chunkSize;
        private readonly int _commandTimeoutSeconds;
        private readonly ConnectorNetworkGuard _networkGuard;
        private readonly IMappingVersionService _mappingVersions;

        public ComplianceJobService(IComplianceJobRepository jobRepository,ILegalHoldService legalHoldService,ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider,IConfiguration configuration, ILogger<ComplianceJobService> logger,
            ConnectorNetworkGuard networkGuard, IMappingVersionService mappingVersions)
        {
            _networkGuard = networkGuard;
            _mappingVersions = mappingVersions;
            _jobRepository = jobRepository;
            _legalHoldService = legalHoldService;
            _context = context;
            _connProtector = dataProtectionProvider.CreateProtector(ConnProtectorPurpose);
            _keyProtector = dataProtectionProvider.CreateProtector(KeyProtectorPurpose);
            _logger = logger;
            _maxAttempts = Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:MaxAttempts") ?? 5, 1, 10);
            _leaseDuration = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:LeaseMinutes") ?? 10, 1, 60));
            _chunkSize = Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:ChunkSize") ?? 5000, 100, 50000);
            _commandTimeoutSeconds = Math.Clamp(configuration.GetValue<int?>("ConnectorJobs:CommandTimeoutSeconds") ?? 120, 10, 900);
            
            var configuredSecret = configuration["ConnectorSecurity:IdentityHmacSecret"]
                ?? configuration["Jwt:Key"]
                ?? "Kavach-Default-Identity-Hmac-Key-Change-In-Production";
            _hmacKeyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecret));
        }

        public async Task<ComplianceJobResponse> CreateAndDryRunAsync(Guid organizationId,CreateComplianceJobRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
                throw new ArgumentException("IdempotencyKey is required.");
            if (request.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep))
                throw new InvalidOperationException(
                    $"Job type '{request.JobType}' is not supported yet. Only Erasure and RetentionSweep are available.");

            var existing = await _jobRepository.GetByIdempotencyKeyAsync(
                request.IdempotencyKey.Trim(), organizationId, cancellationToken);
            if (existing != null)
                return MapToResponse(existing);

            if (request.DataPrincipalId.HasValue)
            {
                var principalExists = await _context.DataPrincipals
                    .AsNoTracking()
                    .AnyAsync(p => p.DataPrincipalId == request.DataPrincipalId.Value
                                   && p.OrganizationId == organizationId,
                        cancellationToken);
                if (!principalExists)
                    throw new KeyNotFoundException("DataPrincipal not found in your organization.");
            }

            var dataSourcesQuery = _context.DataSourceConfigs
                .AsNoTracking()
                .Where(d => d.OrganizationId == organizationId && d.IsActive);

            if (request.TargetDataSourceIds is { Count: > 0 })
            {
                dataSourcesQuery = dataSourcesQuery.Where(d => request.TargetDataSourceIds.Contains(d.Id));
            }

            var dataSources = await dataSourcesQuery.ToListAsync(cancellationToken);
            if (dataSources.Count == 0)
                throw new InvalidOperationException("No active target data sources found for the job.");

            var mappings = await _context.SchemaFieldMappings
                .AsNoTracking()
                .Where(m => m.OrganizationId == organizationId && m.IsActive)
                .ToListAsync(cancellationToken);

            var steps = new List<ComplianceJobStep>();
            var dryRunDetails = new List<object>();
            var anyBlockedByLegalHold = false;
            var anyBlockedByMapping = false;

            foreach (var ds in dataSources)
            {
                // Step 4: external sources are planned on the DPO-approved mapping version, not on live mappings.
                List<SchemaFieldMapping> dsMappings;
                Guid? mappingVersionId = null;
                int? mappingVersionNumber = null;
                string? mappingGateMessage = null;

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
                    }
                }
                else
                {
                    dsMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
                }

                var eligibleMappings = dsMappings.Where(m => !m.IsExemptFromErasure).ToList();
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
                    eligibleColumns = eligibleMappings.Count,
                    exemptColumns = exemptCount,
                    estimatedRows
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
                throw new InvalidOperationException("Cannot approve a blocked job (active legal hold or no approved mapping version). See the step messages.");

            if (job.Status is ComplianceJobStatus.Completed or ComplianceJobStatus.Cancelled)
                return MapToResponse(job);

            job.ApprovedByUserId = approvedByUserId;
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

        public async Task<List<ComplianceJobResponse>> GetByOrganizationAsync(Guid organizationId,ComplianceJobStatus? status = null,CancellationToken cancellationToken = default)
        {
            var list = await _jobRepository.GetByOrganizationAsync(organizationId, status, cancellationToken);
            return list.Select(MapToResponse).ToList();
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
                // Safety: erasure ke alawa koi job type kabhi erasure SQL tak na pahunche
                if (job.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep))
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

                var mappings = await _context.SchemaFieldMappings
                    .AsNoTracking()
                    .Where(m => m.OrganizationId == job.OrganizationId && m.IsActive && !m.IsExemptFromErasure)
                    .ToListAsync(cancellationToken);

                foreach (var step in job.Steps)
                {
                    if (step.Status is ComplianceStepStatus.Completed or ComplianceStepStatus.Blocked)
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

                    var ds = step.DataSource ?? await _context.DataSourceConfigs
                        .AsNoTracking()
                        .FirstOrDefaultAsync(d => d.Id == step.DataSourceId && d.OrganizationId == job.OrganizationId,
                            cancellationToken);

                    if (ds == null || !ds.IsActive)
                    {
                        step.Status = ComplianceStepStatus.Failed;
                        step.ErrorSanitized = "Target data source is inactive or missing.";
                        step.RetryCount += 1;
                        await _jobRepository.UpdateStepAsync(step, cancellationToken);
                        continue;
                    }

                    // Step 4: run on the approved mapping version the dry run was planned on. If a newer version
                    // was approved since, stop and ask for a new dry run, so the DPO's latest decision
                    // (for example a new retention exemption) is never skipped.
                    List<SchemaFieldMapping> stepMappings;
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

                        stepMappings = approvedSet.Mappings.Where(m => !m.IsExemptFromErasure).ToList();
                    }
                    else
                    {
                        stepMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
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
                    else if (ds.DbType != DataSourceDbType.SqlServer)
                    {
                        // Discovery and mapping already work for MySQL/PostgreSQL; their erasure
                        // executors come in a later step. Fail clearly instead of sending
                        // SQL Server syntax to another engine.
                        await FailStepAsync(step,
                            $"[permanent] Erasure execution for {ds.DbType} sources is not available yet.",
                            cancellationToken);
                    }
                    else
                    {
                        await ExecuteExternalSqlErasureAsync(job, step, ds, stepMappings, workerId, cancellationToken);
                    }
                }

                var (status, nextAttempt, completedAt) = DecideOutcome(job);
                await _jobRepository.CompleteAttemptAsync(
                    job.Id, workerId, status, nextAttempt, completedAt, CancellationToken.None);
            }
            catch (LeaseLostException)
            {
                // Job cancel hua ya lease doosre ko mil gayi: job ki state mat chhedo
                _logger.LogWarning("Compliance job {JobId} lost its lease during execution; stopping.", job.Id);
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
                _context.ChangeTracker.Clear();
            }
        }
        public async Task<ComplianceJobResponse?> RetryAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            if (job.Status is not (ComplianceJobStatus.Failed or ComplianceJobStatus.PartiallyCompleted))
                throw new InvalidOperationException("Only Failed or PartiallyCompleted jobs can be retried.");

            if (job.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep))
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
                ? await _context.DataPrincipals
                    .Include(p => p.Identifiers)
                    .FirstOrDefaultAsync(p => p.DataPrincipalId == job.DataPrincipalId.Value
                                              && p.OrganizationId == job.OrganizationId,
                        cancellationToken)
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
                await _context.SaveChangesAsync(cancellationToken);
                step.AffectedRows = 1;
            }

            // Asli verification: DB se dobara padho
            var verified = await _context.DataPrincipals
                .AsNoTracking()
                .AnyAsync(p => p.DataPrincipalId == principal.DataPrincipalId
                               && p.AnonymizedAt != null
                               && p.PasswordHash == null
                               && !p.IsActive,
                    cancellationToken);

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

        private async Task ExecuteExternalSqlErasureAsync(ComplianceJob job,ComplianceJobStep step,DataSourceConfig ds,List<SchemaFieldMapping> stepMappings,
            string workerId,CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(ds.EncryptedExecutionConnStr))
            {
                step.Status = ComplianceStepStatus.Failed;
                step.ErrorSanitized = "[permanent] Execution connection string is not configured.";
                step.RetryCount += 1;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            try
            {
                // Is source par is principal ki saari linked keys (ek se zyada ho sakti hain)
                var lookupValues = new List<string>();
                if (job.DataPrincipalId.HasValue)
                {
                    var maps = await _context.PrincipalIdentityMaps
                        .AsNoTracking()
                        .Where(p => p.OrganizationId == job.OrganizationId
                                    && p.DataSourceId == ds.Id
                                    && p.DataPrincipalId == job.DataPrincipalId.Value)
                        .ToListAsync(cancellationToken);

                    foreach (var map in maps)
                    {
                        var value = _keyProtector.Unprotect(map.EncryptedExternalKey);
                        if (!string.IsNullOrWhiteSpace(value)) lookupValues.Add(value);
                    }
                }

                if (lookupValues.Count == 0)
                {
                    step.Status = ComplianceStepStatus.Completed;
                    step.MatchedRows = 0;
                    step.AffectedRows = 0;
                    step.VerifiedZeroAfter = false; // kuch verify karne ko tha hi nahi
                    step.ErrorSanitized = "No identity link found for this principal in this source; nothing to erase.";
                    step.CompletedAtUtc = DateTime.UtcNow;
                    await _jobRepository.UpdateStepAsync(step, cancellationToken);
                    return;
                }

                var connStr = _connProtector.Unprotect(ds.EncryptedExecutionConnStr);
                var host = ValidateSqlConnectionString(connStr);
                await _networkGuard.EnsureAllowedAsync(host, cancellationToken);

                var result = await SqlServerErasureExecutor.ExecuteAsync(
                    connStr,
                    stepMappings,
                    lookupValues,
                    _chunkSize,
                    _commandTimeoutSeconds,
                    ct => _jobRepository.TryExtendLeaseAsync(job.Id, workerId, DateTime.UtcNow.Add(_leaseDuration), ct),
                    cancellationToken);

                step.MatchedRows = result.MatchedRows;
                step.AffectedRows = result.AffectedRows;
                step.VerifiedZeroAfter = result.Verified;

                if (result.Verified)
                {
                    step.Status = ComplianceStepStatus.Completed;
                    step.ErrorSanitized = null;
                    step.CompletedAtUtc = DateTime.UtcNow;
                }
                else
                {
                    step.Status = ComplianceStepStatus.Failed;
                    step.RetryCount += 1;
                    step.ErrorSanitized = "Verification failed: data is still present after execution. The job will retry.";
                }

                await _jobRepository.UpdateStepAsync(step, cancellationToken);
            }
            catch (LeaseLostException)
            {
                throw; // ExecuteClaimedJobAsync isko sambhalega
            }
            catch (PermanentErasureException ex)
            {
                await FailStepAsync(step, "[permanent] " + ex.Message, cancellationToken);
            }
            catch (ArgumentException ex)
            {
                // Connection string policy violation (apna hi validator, message me secret nahi)
                await FailStepAsync(step, "[permanent] " + ex.Message, cancellationToken);
            }
            catch (SqlException ex)
            {
                var (permanent, message) = SqlServerErasureExecutor.ClassifySqlException(ex);
                await FailStepAsync(step, permanent ? "[permanent] " + message : message, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Unexpected error while erasing on data source {DataSourceId} for job {JobId}.", ds.Id, job.Id);
                await FailStepAsync(step, "Execution failed against the target SQL Server. Check connectivity and permissions.", cancellationToken);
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
        /// <summary>
        /// TLS / login policy checks. Returns the host so the caller can run the shared
        /// ConnectorNetworkGuard (which honours Connectors:AllowPrivateNetworkTargets).
        /// </summary>
        private static string ValidateSqlConnectionString(string connectionString)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
                throw new ArgumentException("Server and Initial Catalog are required.");
            if (builder.IntegratedSecurity || !string.IsNullOrWhiteSpace(builder.AttachDBFilename) || !builder.Encrypt)
                throw new ArgumentException("Connection string violates TLS or security policy.");

            var dataSource = builder.DataSource;
            if (dataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
                dataSource = dataSource[4..];
            return dataSource.Split(',')[0].Split('\\')[0].Trim().Trim('[', ']');
        }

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
                    s.CompletedAtUtc)).ToList());
        }
    }
}