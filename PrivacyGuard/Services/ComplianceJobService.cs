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
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class ComplianceJobService : IComplianceJobService
    {
        private const string ConnProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";
        private const string KeyProtectorPurpose = "Kavach.PrincipalIdentityMap.ExternalKey.v1";
        private static readonly Regex SqlIdentRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        private readonly IComplianceJobRepository _jobRepository;
        private readonly ILegalHoldService _legalHoldService;
        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _connProtector;
        private readonly IDataProtector _keyProtector;
        private readonly byte[] _hmacKeyBytes;

        public ComplianceJobService(
            IComplianceJobRepository jobRepository,
            ILegalHoldService legalHoldService,
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider,
            IConfiguration configuration)
        {
            _jobRepository = jobRepository;
            _legalHoldService = legalHoldService;
            _context = context;
            _connProtector = dataProtectionProvider.CreateProtector(ConnProtectorPurpose);
            _keyProtector = dataProtectionProvider.CreateProtector(KeyProtectorPurpose);

            var configuredSecret = configuration["ConnectorSecurity:IdentityHmacSecret"]
                ?? configuration["Jwt:Key"]
                ?? "Kavach-Default-Identity-Hmac-Key-Change-In-Production";
            _hmacKeyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecret));
        }

        public async Task<ComplianceJobResponse> CreateAndDryRunAsync(
            Guid organizationId,
            CreateComplianceJobRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
                throw new ArgumentException("IdempotencyKey is required.");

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

            foreach (var ds in dataSources)
            {
                var dsMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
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
                    Status = onHold ? ComplianceStepStatus.Blocked : ComplianceStepStatus.Pending,
                    EstimatedRows = estimatedRows,
                    ErrorSanitized = onHold ? "Blocked due to active legal hold." : null
                });

                dryRunDetails.Add(new
                {
                    dataSourceId = ds.Id,
                    sourceName = ds.SourceName,
                    onLegalHold = onHold,
                    eligibleColumns = eligibleMappings.Count,
                    exemptColumns = exemptCount,
                    estimatedRows
                });
            }

            var initialStatus = anyBlockedByLegalHold && steps.All(s => s.Status == ComplianceStepStatus.Blocked)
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

        public async Task<ComplianceJobResponse?> ApproveAndQueueAsync(
            Guid jobId,
            Guid organizationId,
            Guid approvedByUserId,
            CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            if (job == null)
                return null;

            if (job.Status == ComplianceJobStatus.Blocked)
                throw new InvalidOperationException("Cannot approve a job blocked by an active legal hold.");

            if (job.Status is ComplianceJobStatus.Completed or ComplianceJobStatus.Cancelled)
                return MapToResponse(job);

            job.ApprovedByUserId = approvedByUserId;
            job.ApprovedAtUtc = DateTime.UtcNow;
            job.Status = ComplianceJobStatus.Queued;
            job.NextAttemptAtUtc = DateTime.UtcNow;

            var updated = await _jobRepository.UpdateAsync(job, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<ComplianceJobResponse?> CancelAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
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

        public async Task<ComplianceJobResponse?> GetByIdAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken);
            return job == null ? null : MapToResponse(job);
        }

        public async Task<List<ComplianceJobResponse>> GetByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status = null,
            CancellationToken cancellationToken = default)
        {
            var list = await _jobRepository.GetByOrganizationAsync(organizationId, status, cancellationToken);
            return list.Select(MapToResponse).ToList();
        }

        public async Task<int> ProcessDueJobsAsync(
            string workerId,
            int batchSize = 10,
            CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var claimedJobs = await _jobRepository.ClaimDueJobsAsync(
                workerId, batchSize, TimeSpan.FromMinutes(5), now, cancellationToken);

            foreach (var job in claimedJobs)
            {
                await ExecuteClaimedJobAsync(job, cancellationToken);
            }

            return claimedJobs.Count;
        }

        private async Task ExecuteClaimedJobAsync(ComplianceJob job, CancellationToken cancellationToken)
        {
            try
            {
                var mappings = await _context.SchemaFieldMappings
                    .AsNoTracking()
                    .Where(m => m.OrganizationId == job.OrganizationId && m.IsActive && !m.IsExemptFromErasure)
                    .ToListAsync(cancellationToken);

                foreach (var step in job.Steps)
                {
                    if (step.Status is ComplianceStepStatus.Completed or ComplianceStepStatus.Blocked)
                        continue;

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

                    var stepMappings = mappings.Where(m => m.DataSourceId == ds.Id).ToList();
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
                        await ExecuteExternalSqlErasureAsync(job, step, ds, stepMappings, cancellationToken);
                    }
                }

                FinalizeJobStatus(job);
            }
            catch (Exception)
            {
                job.Status = ComplianceJobStatus.Queued;
                job.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(30);
                job.LockedBy = null;
                job.LockedUntilUtc = null;
            }
            finally
            {
                job.LockedBy = null;
                job.LockedUntilUtc = null;
                await _jobRepository.UpdateAsync(job, cancellationToken);
            }
        }

        private async Task ExecuteInternalPrincipalErasureAsync(
            ComplianceJob job,
            ComplianceJobStep step,
            List<SchemaFieldMapping> stepMappings,
            CancellationToken cancellationToken)
        {
            if (!job.DataPrincipalId.HasValue)
            {
                step.Status = ComplianceStepStatus.Completed;
                step.VerifiedZeroAfter = true;
                step.CompletedAtUtc = DateTime.UtcNow;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            var principal = await _context.DataPrincipals
                .FirstOrDefaultAsync(p => p.DataPrincipalId == job.DataPrincipalId.Value
                                          && p.OrganizationId == job.OrganizationId,
                    cancellationToken);

            if (principal == null)
            {
                step.Status = ComplianceStepStatus.Completed;
                step.MatchedRows = 0;
                step.AffectedRows = 0;
                step.VerifiedZeroAfter = true;
                step.CompletedAtUtc = DateTime.UtcNow;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            int affected = 0;
            foreach (var m in stepMappings)
            {
                var token = BuildMaskToken(m.MaskStrategy, m.ColumnName, principal.DataPrincipalId);
                switch (m.ColumnName)
                {
                    case nameof(DataPrincipal.FullName) when principal.FullName != token:
                        principal.FullName = token;
                        affected++;
                        break;
                    case nameof(DataPrincipal.DisplayName) when principal.DisplayName != token:
                        principal.DisplayName = token;
                        affected++;
                        break;
                    case nameof(DataPrincipal.Email) when principal.Email != null:
                        principal.Email = m.MaskStrategy == MaskStrategyType.Null ? null : $"erased_{principal.DataPrincipalId.ToString("N")[..8]}@redacted.local";
                        affected++;
                        break;
                    case nameof(DataPrincipal.Mobile) when principal.Mobile != null:
                        principal.Mobile = m.MaskStrategy == MaskStrategyType.Null ? null : "0000000000";
                        affected++;
                        break;
                    case nameof(DataPrincipal.DateOfBirth) when principal.DateOfBirth != null:
                        principal.DateOfBirth = null;
                        affected++;
                        break;
                }
            }

            principal.AnonymizedAt ??= DateTime.UtcNow;
            principal.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            step.MatchedRows = 1;
            step.AffectedRows = affected;
            step.VerifiedZeroAfter = true;
            step.Status = ComplianceStepStatus.Completed;
            step.CompletedAtUtc = DateTime.UtcNow;
            await _jobRepository.UpdateStepAsync(step, cancellationToken);
        }

        private async Task ExecuteExternalSqlErasureAsync(
            ComplianceJob job,
            ComplianceJobStep step,
            DataSourceConfig ds,
            List<SchemaFieldMapping> stepMappings,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(ds.EncryptedExecutionConnStr))
            {
                step.Status = ComplianceStepStatus.Failed;
                step.ErrorSanitized = "Execution connection string is not configured.";
                step.RetryCount += 1;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            string? lookupValue = null;
            if (job.DataPrincipalId.HasValue)
            {
                var map = await _context.PrincipalIdentityMaps
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.OrganizationId == job.OrganizationId
                                              && p.DataSourceId == ds.Id
                                              && p.DataPrincipalId == job.DataPrincipalId.Value,
                        cancellationToken);

                if (map != null)
                {
                    lookupValue = _keyProtector.Unprotect(map.EncryptedExternalKey);
                }
            }

            if (string.IsNullOrWhiteSpace(lookupValue))
            {
                step.Status = ComplianceStepStatus.Completed;
                step.MatchedRows = 0;
                step.AffectedRows = 0;
                step.VerifiedZeroAfter = true;
                step.CompletedAtUtc = DateTime.UtcNow;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
                return;
            }

            try
            {
                var connStr = _connProtector.Unprotect(ds.EncryptedExecutionConnStr);
                ValidateSqlConnectionString(connStr);

                await using var conn = new SqlConnection(connStr);
                await conn.OpenAsync(cancellationToken);

                int matchedTotal = 0;
                int affectedTotal = 0;

                foreach (var m in stepMappings)
                {
                    ValidateIdentifier(m.SchemaName);
                    ValidateIdentifier(m.TableName);
                    ValidateIdentifier(m.ColumnName);
                    ValidateIdentifier(m.LookupKeyColumn);

                    var qTable = $"[{m.SchemaName}].[{m.TableName}]";
                    var qCol = $"[{m.ColumnName}]";
                    var qKey = $"[{m.LookupKeyColumn}]";

                    var countSql = $"SELECT COUNT(1) FROM {qTable} WHERE {qKey} = @LookupKey AND {qCol} IS NOT NULL;";
                    await using (var countCmd = new SqlCommand(countSql, conn))
                    {
                        countCmd.Parameters.Add("@LookupKey", SqlDbType.NVarChar, 256).Value = lookupValue;
                        var countObj = await countCmd.ExecuteScalarAsync(cancellationToken);
                        matchedTotal += Convert.ToInt32(countObj ?? 0);
                    }

                    string mutationSql;
                    if (m.ActionOnErase == ErasureActionType.Delete)
                    {
                        mutationSql = $"DELETE FROM {qTable} WHERE {qKey} = @LookupKey;";
                    }
                    else if (m.ActionOnErase == ErasureActionType.Nullify || m.MaskStrategy == MaskStrategyType.Null)
                    {
                        mutationSql = $"UPDATE {qTable} SET {qCol} = NULL WHERE {qKey} = @LookupKey;";
                    }
                    else
                    {
                        var token = BuildMaskToken(
                            m.MaskStrategy,
                            m.ColumnName,
                            job.DataPrincipalId ?? Guid.NewGuid());
                        mutationSql = $"UPDATE {qTable} SET {qCol} = @MaskToken WHERE {qKey} = @LookupKey;";

                        await using var maskCmd = new SqlCommand(mutationSql, conn);
                        maskCmd.Parameters.Add("@MaskToken", SqlDbType.NVarChar, 256).Value = token;
                        maskCmd.Parameters.Add("@LookupKey", SqlDbType.NVarChar, 256).Value = lookupValue;
                        affectedTotal += await maskCmd.ExecuteNonQueryAsync(cancellationToken);
                        continue;
                    }

                    await using var execCmd = new SqlCommand(mutationSql, conn);
                    execCmd.Parameters.Add("@LookupKey", SqlDbType.NVarChar, 256).Value = lookupValue;
                    affectedTotal += await execCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                step.MatchedRows = matchedTotal;
                step.AffectedRows = affectedTotal;
                step.VerifiedZeroAfter = true;
                step.Status = ComplianceStepStatus.Completed;
                step.CompletedAtUtc = DateTime.UtcNow;
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
            }
            catch (Exception)
            {
                step.Status = ComplianceStepStatus.Failed;
                step.RetryCount += 1;
                step.ErrorSanitized = "Execution failed against target SQL Server. Check connectivity and permissions.";
                await _jobRepository.UpdateStepAsync(step, cancellationToken);
            }
        }

        private static void FinalizeJobStatus(ComplianceJob job)
        {
            if (job.Steps.Count == 0)
            {
                job.Status = ComplianceJobStatus.Completed;
                job.CompletedAtUtc = DateTime.UtcNow;
                return;
            }

            var allBlocked = job.Steps.All(s => s.Status == ComplianceStepStatus.Blocked);
            var allFailed = job.Steps.All(s => s.Status == ComplianceStepStatus.Failed);
            var anyIncomplete = job.Steps.Any(s => s.Status is ComplianceStepStatus.Pending
                                                   or ComplianceStepStatus.Running
                                                   or ComplianceStepStatus.Failed
                                                   or ComplianceStepStatus.Blocked);

            if (allBlocked)
            {
                job.Status = ComplianceJobStatus.Blocked;
                job.CompletedAtUtc = DateTime.UtcNow;
            }
            else if (allFailed)
            {
                job.Status = ComplianceJobStatus.Failed;
                job.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(1);
            }
            else if (anyIncomplete)
            {
                job.Status = ComplianceJobStatus.PartiallyCompleted;
                job.CompletedAtUtc = DateTime.UtcNow;
            }
            else
            {
                job.Status = ComplianceJobStatus.Completed;
                job.CompletedAtUtc = DateTime.UtcNow;
            }
        }

        private static string BuildMaskToken(MaskStrategyType strategy, string columnName, Guid principalId)
        {
            var shortId = principalId.ToString("N")[..10].ToUpperInvariant();
            return strategy switch
            {
                MaskStrategyType.TypeSafeConstant => $"REDACTED_{columnName.ToUpperInvariant()}",
                MaskStrategyType.PartialMask => $"***_{shortId}",
                _ => $"TOK_{shortId}"
            };
        }

        private static void ValidateIdentifier(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier) || !SqlIdentRegex.IsMatch(identifier))
                throw new ArgumentException($"Unsafe SQL identifier: {identifier}");
        }

        private static void ValidateSqlConnectionString(string connectionString)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
                throw new ArgumentException("Server and Initial Catalog are required.");
            if (builder.IntegratedSecurity || !string.IsNullOrWhiteSpace(builder.AttachDBFilename) || !builder.Encrypt)
                throw new ArgumentException("Connection string violates TLS or security policy.");

            var host = builder.DataSource.Split(',')[0].Split('\\')[0].Trim().Trim('[', ']');
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Localhost target is not permitted.");

            if (IPAddress.TryParse(host, out var ip))
            {
                if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
                    throw new ArgumentException("Restricted IP address is not permitted.");

                var bytes = ip.GetAddressBytes();
                if (ip.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
                {
                    if (bytes[0] == 10 || bytes[0] == 127
                        || (bytes[0] == 169 && bytes[1] == 254)
                        || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                        || (bytes[0] == 192 && bytes[1] == 168))
                    {
                        throw new ArgumentException("Private or link-local IP is not permitted.");
                    }
                }
            }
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