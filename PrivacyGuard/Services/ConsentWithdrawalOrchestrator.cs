using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Connectors;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.Data;
using System.Data.Common;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PrivacyGuard.Services;

public sealed class ConsentWithdrawalOrchestrator : IConsentWithdrawalOrchestrator
{
    private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";

    private readonly ApplicationDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly IDataProtector _protector;
    private readonly ISourceConnectorFactory _sourceConnectors;
    private readonly ConnectorNetworkGuard _networkGuard;
    private readonly ILogger<ConsentWithdrawalOrchestrator> _logger;

    public ConsentWithdrawalOrchestrator(
        ApplicationDbContext db,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IDataProtectionProvider dataProtectionProvider,
        ISourceConnectorFactory sourceConnectors,
        ConnectorNetworkGuard networkGuard,
        ILogger<ConsentWithdrawalOrchestrator> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        _sourceConnectors = sourceConnectors;
        _networkGuard = networkGuard;
        _logger = logger;
    }

    public async Task<WithdrawalOrchestrationResultDto> OrchestrateWithdrawalAsync(
        Guid consentRecordId,
        Guid organizationId,
        WithdrawConsentRequestDto? request = null,
        Guid? requiredDataPrincipalId = null,
        CancellationToken cancellationToken = default)
    {
        var oldRecord = await _db.ConsentRecords
            .Include(r => r.ConsentDetails)
                .ThenInclude(d => d.ConsentPurpose)
                    .ThenInclude(p => p.Processors)
                        .ThenInclude(pp => pp.DataProcessor)
            .FirstOrDefaultAsync(r => r.ConsentRecordId == consentRecordId
                && r.OrganizationId == organizationId, cancellationToken);

        if (oldRecord is null)
            return new WithdrawalOrchestrationResultDto { IsSuccess = false, Message = "Consent record not found." };

        if (requiredDataPrincipalId.HasValue && oldRecord.DataPrincipalId != requiredDataPrincipalId.Value)
            return new WithdrawalOrchestrationResultDto { IsSuccess = false, Message = "Access denied for this data principal." };

        var targetPurposeIds = request?.PurposeIds?.Where(id => id != Guid.Empty).Distinct().ToHashSet();
        bool withdrawAll = targetPurposeIds is null || targetPurposeIds.Count == 0;

        var now = DateTime.UtcNow;
        var newRecord = new ConsentRecord
        {
            ConsentRecordId = Guid.NewGuid(),
            OrganizationId = organizationId,
            DataPrincipalId = oldRecord.DataPrincipalId,
            Channel = oldRecord.Channel,
            Language = oldRecord.Language,
            ReferenceNumber = oldRecord.ReferenceNumber,
            ReceiptId = $"RCP-{now:yyyyMMdd}-{RandomNumberGenerator.GetInt32(100000, 1000000)}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            PreviousRecordId = oldRecord.ConsentRecordId,
            Version = oldRecord.Version + 1,
            CreatedAt = now
        };

        var withdrawnDetails = new List<ConsentDetail>();
        bool anyRemainingActive = false;

        foreach (var oldDetail in oldRecord.ConsentDetails)
        {
            bool shouldWithdrawThisPurpose = withdrawAll || targetPurposeIds!.Contains(oldDetail.ConsentPurposeId);

            if (shouldWithdrawThisPurpose)
            {
                var withdrawnDetail = new ConsentDetail
                {
                    ConsentDetailId = Guid.NewGuid(),
                    ConsentRecordId = newRecord.ConsentRecordId,
                    ConsentPurposeId = oldDetail.ConsentPurposeId,
                    ConsentPurpose = oldDetail.ConsentPurpose,
                    Decision = "No",
                    Status = "Withdrawn",
                    ExpiryDate = null
                };
                newRecord.ConsentDetails.Add(withdrawnDetail);
                withdrawnDetails.Add(withdrawnDetail);
            }
            else
            {
                bool stillGranted = string.Equals(oldDetail.Decision, "Yes", StringComparison.OrdinalIgnoreCase)
                                    && string.Equals(oldDetail.Status, "Active", StringComparison.OrdinalIgnoreCase);
                if (stillGranted) anyRemainingActive = true;

                newRecord.ConsentDetails.Add(new ConsentDetail
                {
                    ConsentDetailId = Guid.NewGuid(),
                    ConsentRecordId = newRecord.ConsentRecordId,
                    ConsentPurposeId = oldDetail.ConsentPurposeId,
                    ConsentPurpose = oldDetail.ConsentPurpose,
                    Decision = oldDetail.Decision,
                    Status = oldDetail.Status,
                    ExpiryDate = oldDetail.ExpiryDate
                });
            }
        }

        if (withdrawnDetails.Count == 0)
            return new WithdrawalOrchestrationResultDto { IsSuccess = false, Message = "No matching purposes found in consent record to withdraw." };

        newRecord.OverallStatus = anyRemainingActive ? ConsentStatus.PartiallyGranted : ConsentStatus.Withdrawn;

        var withdrawnPurposeIds = withdrawnDetails.Select(d => d.ConsentPurposeId).Distinct().ToList();
        var withdrawnPurposeCodes = withdrawnDetails
            .Select(d => d.ConsentPurpose?.Code ?? d.ConsentPurposeId.ToString())
            .Distinct()
            .ToList();

        var artifactPayload = new
        {
            newRecord.ReceiptId,
            newRecord.ReferenceNumber,
            newRecord.DataPrincipalId,
            newRecord.Version,
            Action = withdrawAll ? "FullWithdrawal" : "GranularWithdrawal",
            WithdrawnPurposeCodes = withdrawnPurposeCodes,
            Reason = request?.Reason,
            TimestampUtc = now
        };
        newRecord.ArtifactHash = ComputeSha256(JsonSerializer.Serialize(artifactPayload));
        newRecord.KeyId = "ED25519-KEY-001";
        newRecord.DigitalSignature = "SIGNED_KAVACH_ORCHESTRATOR";

        _db.ConsentRecords.Add(newRecord);

        var principal = await _db.DataPrincipals
            .AsNoTracking()
            .FirstOrDefaultAsync(dp => dp.DataPrincipalId == oldRecord.DataPrincipalId && dp.OrganizationId == organizationId, cancellationToken);

        var principalExternalRef = principal?.ExternalReferenceId ?? principal?.ReferenceId;

        // =========================================================================
        // CHANNEL 1: WEBHOOK DOWNSTREAM NOTIFICATIONS (Linked DataProcessors)
        // =========================================================================
        var processorPurposesMap = new Dictionary<Guid, (DataProcessor Processor, List<ConsentPurpose> Purposes)>();

        foreach (var detail in withdrawnDetails)
        {
            if (detail.ConsentPurpose?.Processors is null) continue;
            foreach (var mapping in detail.ConsentPurpose.Processors)
            {
                if (mapping.DataProcessor is null) continue;
                if (!processorPurposesMap.TryGetValue(mapping.DataProcessorId, out var entry))
                {
                    entry = (mapping.DataProcessor, new List<ConsentPurpose>());
                    processorPurposesMap[mapping.DataProcessorId] = entry;
                }
                if (!entry.Purposes.Any(p => p.ConsentPurposeId == detail.ConsentPurposeId))
                    entry.Purposes.Add(detail.ConsentPurpose);
            }
        }

        var immediateDispatches = new List<ConsentWithdrawalDispatch>();

        foreach (var (_, (processor, purposes)) in processorPurposesMap)
        {
            var eventId = $"evt_wh_{now:yyyyMMddHHmmss}_{Guid.NewGuid():N}";
            var pIds = purposes.Select(p => p.ConsentPurposeId).ToList();
            var pCodes = purposes.Select(p => p.Code).ToList();

            var webhookEnvelope = new
            {
                eventId,
                eventType = "consent.withdrawn",
                channel = "Webhook",
                organizationId,
                consentRecordId = newRecord.ConsentRecordId,
                receiptId = newRecord.ReceiptId,
                referenceNumber = newRecord.ReferenceNumber,
                dataPrincipalId = newRecord.DataPrincipalId,
                externalReferenceId = principalExternalRef,
                processorCode = processor.Code,
                withdrawnPurposes = purposes.Select(p => new { p.ConsentPurposeId, p.Code, p.ShortName }),
                reason = request?.Reason,
                occurredAtUtc = now,
                ackCallbackUrl = "/api/webhooks/ack"
            };

            var payloadJson = JsonSerializer.Serialize(webhookEnvelope);
            bool hasActiveWebhook = processor.IsWebhookActive && !string.IsNullOrWhiteSpace(processor.WebhookUrl);

            var dispatch = new ConsentWithdrawalDispatch
            {
                DispatchId = Guid.NewGuid(),
                EventId = eventId,
                Channel = "Webhook",
                OrganizationId = organizationId,
                ConsentRecordId = newRecord.ConsentRecordId,
                DataPrincipalId = newRecord.DataPrincipalId,
                DataProcessorId = processor.DataProcessorId,
                DataProcessor = processor,
                WithdrawnPurposeIdsJson = JsonSerializer.Serialize(pIds),
                WithdrawnPurposeCodesJson = JsonSerializer.Serialize(pCodes),
                PayloadJson = payloadJson,
                PayloadSha256 = ComputeSha256(payloadJson),
                Status = hasActiveWebhook ? "Pending" : "SkippedNoWebhook",
                AttemptCount = 0,
                MaxAttempts = 5,
                NextAttemptAtUtc = now,
                LastErrorMessage = hasActiveWebhook ? null : "Downstream processor webhook is inactive or WebhookUrl is not configured.",
                CreatedAtUtc = now
            };

            _db.ConsentWithdrawalDispatches.Add(dispatch);
            if (hasActiveWebhook)
                immediateDispatches.Add(dispatch);
        }

        // =========================================================================
        // CHANNEL 2: DIRECT DB CONNECTOR ENFORCEMENT (SQL Server / MySQL / PostgreSQL)
        // Triggered when overall consent is Withdrawn (and principal is not on Legal Hold)
        // =========================================================================
        if (newRecord.OverallStatus == ConsentStatus.Withdrawn && principal is not null && !principal.IsOnLegalHold)
        {
            var directDbSources = await _db.DataSourceConfigs
                .Where(ds => ds.OrganizationId == organizationId
                    && ds.IsActive
                    && ds.DbType != DataSourceDbType.Internal
                    && ds.ConnectionMode == "DirectTls")
                .ToListAsync(cancellationToken);

            foreach (var ds in directDbSources)
            {
                var dbEventId = $"evt_db_{now:yyyyMMddHHmmss}_{Guid.NewGuid():N}";
                bool canExecute = !string.IsNullOrWhiteSpace(ds.EncryptedExecutionConnStr);

                var dbEnvelope = new
                {
                    eventId = dbEventId,
                    eventType = "consent.withdrawn.direct_db",
                    channel = "DirectDb",
                    organizationId,
                    dataSourceId = ds.Id,
                    sourceName = ds.SourceName,
                    dbType = ds.DbType.ToString(),
                    consentRecordId = newRecord.ConsentRecordId,
                    receiptId = newRecord.ReceiptId,
                    dataPrincipalId = newRecord.DataPrincipalId,
                    externalReferenceId = principalExternalRef,
                    withdrawnPurposeCodes = withdrawnPurposeCodes,
                    occurredAtUtc = now
                };

                var dbPayloadJson = JsonSerializer.Serialize(dbEnvelope);

                var dbDispatch = new ConsentWithdrawalDispatch
                {
                    DispatchId = Guid.NewGuid(),
                    EventId = dbEventId,
                    Channel = "DirectDb",
                    OrganizationId = organizationId,
                    ConsentRecordId = newRecord.ConsentRecordId,
                    DataPrincipalId = newRecord.DataPrincipalId,
                    DataSourceId = ds.Id,
                    DataSource = ds,
                    WithdrawnPurposeIdsJson = JsonSerializer.Serialize(withdrawnPurposeIds),
                    WithdrawnPurposeCodesJson = JsonSerializer.Serialize(withdrawnPurposeCodes),
                    PayloadJson = dbPayloadJson,
                    PayloadSha256 = ComputeSha256(dbPayloadJson),
                    Status = canExecute ? "Pending" : "SkippedNoWebhook",
                    AttemptCount = 0,
                    MaxAttempts = 5,
                    NextAttemptAtUtc = now,
                    LastErrorMessage = canExecute ? null : "Direct DB source has no write/execution connection string configured.",
                    CreatedAtUtc = now
                };

                _db.ConsentWithdrawalDispatches.Add(dbDispatch);
                if (canExecute)
                    immediateDispatches.Add(dbDispatch);
            }
        }

        // Atomic commit: ConsentRecord + Outbox Dispatches (Webhook + DirectDb)
        await _db.SaveChangesAsync(cancellationToken);

        // Immediate first-attempt execution for both Webhooks & Direct DB Connectors
        foreach (var dispatch in immediateDispatches)
        {
            await DispatchSingleAsync(dispatch, cancellationToken);
        }

        if (immediateDispatches.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return new WithdrawalOrchestrationResultDto
        {
            IsSuccess = true,
            Message = "Consent withdrawn and downstream orchestration (Webhook + Direct DB) initiated.",
            NewConsentRecordId = newRecord.ConsentRecordId,
            NewReceiptId = newRecord.ReceiptId,
            ArtifactHash = newRecord.ArtifactHash,
            WithdrawnPurposes = withdrawnPurposeCodes,
            DownstreamNotificationsQueued = immediateDispatches.Count
        };
    }

    public async Task<int> ProcessPendingDispatchesAsync(int batchSize = 25, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var dueDispatches = await _db.ConsentWithdrawalDispatches
            .Include(d => d.DataProcessor)
            .Include(d => d.DataSource)
            .Where(d => (d.Status == "Pending" || d.Status == "Retrying")
                && d.NextAttemptAtUtc <= now
                && d.AttemptCount < d.MaxAttempts)
            .OrderBy(d => d.NextAttemptAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (dueDispatches.Count == 0)
            return 0;

        foreach (var dispatch in dueDispatches)
        {
            await DispatchSingleAsync(dispatch, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return dueDispatches.Count;
    }

    private async Task DispatchSingleAsync(ConsentWithdrawalDispatch dispatch, CancellationToken cancellationToken)
    {
        if (string.Equals(dispatch.Channel, "DirectDb", StringComparison.OrdinalIgnoreCase))
        {
            await ExecuteDirectDbEnforcementAsync(dispatch, cancellationToken);
            return;
        }

        if (dispatch.DataProcessor is null ||
            !dispatch.DataProcessor.IsWebhookActive ||
            string.IsNullOrWhiteSpace(dispatch.DataProcessor.WebhookUrl))
        {
            dispatch.Status = "SkippedNoWebhook";
            dispatch.LastErrorMessage = "Processor webhook disabled or URL missing.";
            return;
        }

        await AttemptWebhookDispatchAsync(dispatch, dispatch.DataProcessor, cancellationToken);
    }

    // =========================================================================
    // DIRECT DB CONNECTOR ENFORCEMENT (Self-contained — no ErasureExecutor needed)
    // =========================================================================
    private async Task ExecuteDirectDbEnforcementAsync(
        ConsentWithdrawalDispatch dispatch,
        CancellationToken cancellationToken)
    {
        var attemptTime = DateTime.UtcNow;
        dispatch.AttemptCount += 1;
        dispatch.LastAttemptAtUtc = attemptTime;

        try
        {
            var ds = dispatch.DataSource ?? await _db.DataSourceConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == dispatch.DataSourceId, cancellationToken);

            if (ds is null || !ds.IsActive || string.IsNullOrWhiteSpace(ds.EncryptedExecutionConnStr))
            {
                dispatch.Status = "FailedPermanent";
                dispatch.LastErrorMessage = "DataSource not found, inactive, or missing execution credentials.";
                return;
            }

            var principal = await _db.DataPrincipals
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.DataPrincipalId == dispatch.DataPrincipalId && p.OrganizationId == dispatch.OrganizationId, cancellationToken);

            if (principal is null)
            {
                dispatch.Status = "FailedPermanent";
                dispatch.LastErrorMessage = "DataPrincipal not found.";
                return;
            }

            if (principal.IsOnLegalHold)
            {
                dispatch.Status = "SkippedNoWebhook";
                dispatch.LastErrorMessage = $"Blocked by Legal Hold: {principal.LegalHoldReason ?? "Active hold"}";
                return;
            }

            var mappings = await LoadEffectiveMappingsAsync(dispatch.OrganizationId, ds.Id, cancellationToken);
            if (mappings.Count == 0)
            {
                dispatch.Status = "SkippedNoWebhook";
                dispatch.LastErrorMessage = "No active non-exempt schema field mappings configured for this Direct DB source.";
                return;
            }

            var lookupValues = await CollectPrincipalLookupValuesAsync(principal, ds.Id, cancellationToken);
            if (lookupValues.Count == 0)
            {
                dispatch.Status = "Acknowledged";
                dispatch.DeliveredAtUtc = attemptTime;
                dispatch.AcknowledgedAtUtc = attemptTime;
                dispatch.ProcessorAckReference = "DB_NO_LOOKUP_KEYS";
                dispatch.ProcessorAckNotes = "[Skipped] No lookup identifiers found for this principal.";
                return;
            }

            var execConnStr = _protector.Unprotect(ds.EncryptedExecutionConnStr);
            var sourceConnector = _sourceConnectors.Get(ds.DbType);
            sourceConnector.Validate(execConnStr);
            await _networkGuard.EnsureAllowedAsync(sourceConnector.Parse(execConnStr).Host, cancellationToken);

            var (matchedRows, affectedRows) = await ExecuteRedactionDirectlyAsync(
                ds.DbType, execConnStr, mappings, lookupValues, cancellationToken);

            dispatch.Status = "Acknowledged";
            dispatch.LastHttpStatusCode = 200;
            dispatch.DeliveredAtUtc = attemptTime;
            dispatch.AcknowledgedAtUtc = DateTime.UtcNow;
            dispatch.ProcessorAckReference = $"DB_{ds.DbType}_MATCHED:{matchedRows}_AFFECTED:{affectedRows}";
            dispatch.ProcessorAckNotes = $"[Executed] Matched={matchedRows}, Affected={affectedRows}";
            dispatch.LastErrorMessage = null;
        }
        catch (ArgumentException aex)
        {
            dispatch.Status = "FailedPermanent";
            dispatch.LastErrorMessage = aex.Message.Length > 950 ? aex.Message[..950] : aex.Message;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Direct DB withdrawal enforcement failed for EventId {EventId} on DataSource {DataSourceId} (Attempt {Attempt}/{Max})",
                dispatch.EventId, dispatch.DataSourceId, dispatch.AttemptCount, dispatch.MaxAttempts);

            ScheduleRetryOrFail(dispatch, ex.Message, attemptTime);
        }
    }

    private static async Task<(int MatchedRows, int AffectedRows)> ExecuteRedactionDirectlyAsync(
            DataSourceDbType dbType,
            string connectionString,
            List<SchemaFieldMapping> mappings,
            List<string> lookupValues,
            CancellationToken ct)
    {
        if (dbType != DataSourceDbType.SqlServer)
            throw new ArgumentException($"Direct SQL execution currently supports SqlServer (got {dbType}).");

        int totalMatched = 0;
        int totalAffected = 0;

        // Group mappings by (SchemaName, TableName, LookupKeyColumn)
        var tableGroups = mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.TableName)
                     && !string.IsNullOrWhiteSpace(m.ColumnName)
                     && !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
            .GroupBy(m => new
            {
                Schema = string.IsNullOrWhiteSpace(m.SchemaName) ? "dbo" : m.SchemaName.Trim(),
                Table = m.TableName.Trim(),
                LookupCol = m.LookupKeyColumn.Trim()
            });

        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);

        foreach (var group in tableGroups)
        {
            var targetCols = group
                .Select(m => m.ColumnName.Trim())
                .Where(c => !c.Equals(group.Key.LookupCol, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (targetCols.Count == 0)
                continue;

            var quotedTable = $"{QuoteSqlServerIdentifier(group.Key.Schema)}.{QuoteSqlServerIdentifier(group.Key.Table)}";
            var quotedLookupCol = QuoteSqlServerIdentifier(group.Key.LookupCol);
            var setClause = string.Join(", ", targetCols.Select(c => $"{QuoteSqlServerIdentifier(c)} = N'REDACTED'"));

            foreach (var val in lookupValues)
            {
                var sql = $"UPDATE {quotedTable} SET {setClause} WHERE CAST({quotedLookupCol} AS NVARCHAR(400)) = @lookupVal;";

                await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
                cmd.Parameters.AddWithValue("@lookupVal", val);

                var rows = await cmd.ExecuteNonQueryAsync(ct);
                totalMatched += rows;
                totalAffected += rows;
            }
        }

        return (totalMatched, totalAffected);
    }

    private static string QuoteSqlServerIdentifier(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Contains(']'))
            throw new ArgumentException($"Invalid SQL identifier: {identifier}");

        return $"[{identifier}]";
    }

    private async Task<List<SchemaFieldMapping>> LoadEffectiveMappingsAsync(
        Guid organizationId, Guid dataSourceId, CancellationToken ct)
    {
        var approvedVersion = await _db.MappingVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.OrganizationId == organizationId
                && v.DataSourceId == dataSourceId
                && v.Status == MappingVersionStatus.Approved, ct);

        if (approvedVersion is not null)
        {
            var snapshot = MappingSnapshotBuilder.Deserialize(approvedVersion.SnapshotJson);
            return MappingSnapshotBuilder.ToMappings(snapshot, organizationId, dataSourceId)
                .Where(m => !m.IsExemptFromErasure)
                .ToList();
        }

        return await _db.SchemaFieldMappings
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId
                && m.DataSourceId == dataSourceId
                && m.IsActive
                && !m.IsExemptFromErasure)
            .ToListAsync(ct);
    }

    private async Task<List<string>> CollectPrincipalLookupValuesAsync(
        DataPrincipal principal, Guid dataSourceId, CancellationToken ct)
    {
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(principal.ExternalReferenceId)) values.Add(principal.ExternalReferenceId.Trim());
        if (!string.IsNullOrWhiteSpace(principal.Email)) values.Add(principal.Email.Trim());
        if (!string.IsNullOrWhiteSpace(principal.Mobile)) values.Add(principal.Mobile.Trim());
        if (!string.IsNullOrWhiteSpace(principal.ConsumerNo)) values.Add(principal.ConsumerNo.Trim());

        var mappedKeys = await _db.PrincipalIdentityMaps
            .AsNoTracking()
            .Where(m => m.OrganizationId == principal.OrganizationId
                && m.DataSourceId == dataSourceId
                && m.DataPrincipalId == principal.DataPrincipalId)
            .Select(m => m.EncryptedExternalKey)
            .ToListAsync(ct);

        foreach (var enc in mappedKeys)
        {
            if (string.IsNullOrWhiteSpace(enc)) continue;
            try
            {
                var plain = _protector.Unprotect(enc);
                if (!string.IsNullOrWhiteSpace(plain)) values.Add(plain.Trim());
            }
            catch
            {
                // Ignore undecryptable legacy key
            }
        }

        return values.ToList();
    }

    // =========================================================================
    // WEBHOOK DISPATCH
    // =========================================================================
    private async Task AttemptWebhookDispatchAsync(
        ConsentWithdrawalDispatch dispatch,
        DataProcessor processor,
        CancellationToken cancellationToken)
    {
        var attemptTime = DateTime.UtcNow;
        dispatch.AttemptCount += 1;
        dispatch.LastAttemptAtUtc = attemptTime;

        try
        {
            var client = _httpClientFactory.CreateClient("KavachDownstreamWebhook");
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(processor.TimeoutSeconds, 3, 60));

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, processor.WebhookUrl);
            httpRequest.Content = new StringContent(dispatch.PayloadJson, Encoding.UTF8, "application/json");
            httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            httpRequest.Headers.TryAddWithoutValidation("X-Kavach-Event-Id", dispatch.EventId);
            httpRequest.Headers.TryAddWithoutValidation("X-Kavach-Event-Type", "consent.withdrawn");

            var signingSecret = !string.IsNullOrWhiteSpace(processor.EncryptedWebhookSecret)
                ? processor.EncryptedWebhookSecret
                : (_configuration["WebhookSecurity:DefaultSigningSecret"] ?? "kavach-dev-webhook-secret");

            var signature = ComputeHmacSha256(dispatch.PayloadJson, signingSecret);
            httpRequest.Headers.TryAddWithoutValidation("X-Kavach-Signature", $"sha256={signature}");

            using var response = await client.SendAsync(httpRequest, cancellationToken);
            dispatch.LastHttpStatusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                dispatch.Status = "Dispatched";
                dispatch.DeliveredAtUtc = attemptTime;
                dispatch.LastErrorMessage = null;
            }
            else
            {
                var bodySnippet = await response.Content.ReadAsStringAsync(cancellationToken);
                if (bodySnippet.Length > 400) bodySnippet = bodySnippet[..400];
                ScheduleRetryOrFail(dispatch, $"HTTP {(int)response.StatusCode}: {bodySnippet}", attemptTime);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Webhook dispatch failed for EventId {EventId} to Processor {ProcessorCode} (Attempt {Attempt}/{Max})",
                dispatch.EventId, processor.Code, dispatch.AttemptCount, dispatch.MaxAttempts);

            ScheduleRetryOrFail(dispatch, ex.Message, attemptTime);
        }
    }

    private static void ScheduleRetryOrFail(ConsentWithdrawalDispatch dispatch, string errorMessage, DateTime attemptTime)
    {
        dispatch.LastErrorMessage = errorMessage.Length > 950 ? errorMessage[..950] : errorMessage;

        if (dispatch.AttemptCount >= dispatch.MaxAttempts)
        {
            dispatch.Status = "FailedPermanent";
            return;
        }

        var delay = dispatch.AttemptCount switch
        {
            1 => TimeSpan.FromMinutes(1),
            2 => TimeSpan.FromMinutes(5),
            3 => TimeSpan.FromMinutes(30),
            _ => TimeSpan.FromHours(2)
        };

        dispatch.Status = "Retrying";
        dispatch.NextAttemptAtUtc = attemptTime.Add(delay);
    }

    public async Task<(bool IsSuccess, string Message)> RecordProcessorAcknowledgementAsync(
        ProcessorAckRequestDto ack,
        string? incomingSignatureHeader,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ack.EventId))
            return (false, "EventId is required.");

        var dispatch = await _db.ConsentWithdrawalDispatches
            .Include(d => d.DataProcessor)
            .FirstOrDefaultAsync(d => d.EventId == ack.EventId.Trim(), cancellationToken);

        if (dispatch is null)
            return (false, "Dispatch event not found.");

        if (!string.IsNullOrWhiteSpace(incomingSignatureHeader))
        {
            var secret = !string.IsNullOrWhiteSpace(dispatch.DataProcessor?.EncryptedWebhookSecret)
                ? dispatch.DataProcessor.EncryptedWebhookSecret
                : (_configuration["WebhookSecurity:DefaultSigningSecret"] ?? "kavach-dev-webhook-secret");

            var expected = $"sha256={ComputeHmacSha256(dispatch.EventId, secret)}";
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(incomingSignatureHeader.Trim())))
            {
                return (false, "Invalid webhook acknowledgement signature.");
            }
        }

        if (dispatch.Status == "Acknowledged")
            return (true, "Event was already acknowledged.");

        var now = DateTime.UtcNow;
        dispatch.Status = "Acknowledged";
        dispatch.DeliveredAtUtc ??= now;
        dispatch.AcknowledgedAtUtc = now;
        dispatch.ProcessorAckReference = ack.ProcessorReferenceId?.Trim();
        dispatch.ProcessorAckNotes = $"[{ack.Status}] {ack.Notes}".Trim();
        dispatch.LastErrorMessage = null;

        await _db.SaveChangesAsync(cancellationToken);
        return (true, "Downstream processor acknowledgement recorded.");
    }

    public async Task<WithdrawalAuditEvidenceDto?> GetAuditEvidenceAsync(
        Guid consentRecordId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var record = await _db.ConsentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.ConsentRecordId == consentRecordId
                && r.OrganizationId == organizationId, cancellationToken);

        if (record is null)
            return null;

        var dispatches = await _db.ConsentWithdrawalDispatches
            .AsNoTracking()
            .Include(d => d.DataProcessor)
            .Include(d => d.DataSource)
            .Where(d => d.ConsentRecordId == consentRecordId && d.OrganizationId == organizationId)
            .OrderBy(d => d.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return new WithdrawalAuditEvidenceDto
        {
            ConsentRecordId = record.ConsentRecordId,
            ReceiptId = record.ReceiptId,
            ReferenceNumber = record.ReferenceNumber,
            DataPrincipalId = record.DataPrincipalId,
            OverallStatus = record.OverallStatus.ToString(),
            ArtifactHash = record.ArtifactHash,
            WithdrawnAtUtc = record.CreatedAt,
            DownstreamDispatches = dispatches.Select(d => new DownstreamDispatchEvidenceDto
            {
                DispatchId = d.DispatchId,
                EventId = d.EventId,
                Channel = d.Channel,
                DataProcessorId = d.DataProcessorId,
                DataSourceId = d.DataSourceId,
                ProcessorName = d.Channel == "DirectDb"
                    ? (d.DataSource?.SourceName ?? "Direct DB Source")
                    : (d.DataProcessor?.LegalName ?? d.DataProcessor?.Processor ?? "Unknown Processor"),
                ProcessorCode = d.Channel == "DirectDb"
                    ? (d.DataSource?.DbType.ToString() ?? "DirectDb")
                    : (d.DataProcessor?.Code ?? string.Empty),
                Status = d.Status,
                AttemptCount = d.AttemptCount,
                LastHttpStatusCode = d.LastHttpStatusCode,
                DeliveredAtUtc = d.DeliveredAtUtc,
                AcknowledgedAtUtc = d.AcknowledgedAtUtc,
                ProcessorAckReference = d.ProcessorAckReference,
                ProcessorAckNotes = d.ProcessorAckNotes,
                PayloadSha256 = d.PayloadSha256,
                LastErrorMessage = d.LastErrorMessage
            }).ToList()
        };
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string ComputeHmacSha256(string payload, string secret)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        using var hmac = new HMACSHA256(keyBytes);
        return Convert.ToHexString(hmac.ComputeHash(payloadBytes)).ToLowerInvariant();
    }
}