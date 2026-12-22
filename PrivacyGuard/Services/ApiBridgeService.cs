using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public sealed class ApiBridgeService : IApiBridgeService
    {
        public const string SecretProtectorPurpose = "Kavach.ApiBridge.OutboundSecret.v1";
        private const string ResultProtectorPurpose = "Kavach.ApiBridge.ResultData.v1";
        public const string ResultsPath = "/api/v1/webhooks/api-bridge/results";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly IApiBridgeRequestRepository _requests;
        private readonly IApiBridgeClient _client;
        private readonly IPrincipalIdentityMapService _identityMaps;
        private readonly IDsarExportStore _dsarStore;
        private readonly IProviderCredentialService _webhookKeys;
        private readonly IComplianceJobRepository _jobs;
        private readonly IDataSourceRepository _dataSources;
        private readonly IDataProtector _secretProtector;
        private readonly IDataProtector _resultProtector;
        private readonly IngestionOptions _options;
        private readonly string? _callbackUrl;
        private readonly TimeSpan _maxWait;
        private readonly ILogger<ApiBridgeService> _logger;

        public ApiBridgeService(
            IApiBridgeRequestRepository requests,
            IApiBridgeClient client,
            IPrincipalIdentityMapService identityMaps,
            IDsarExportStore dsarStore,
            IProviderCredentialService webhookKeys,
            IComplianceJobRepository jobs,
            IDataSourceRepository dataSources,
            IDataProtectionProvider dataProtectionProvider,
            IOptions<IngestionOptions> options,
            IConfiguration configuration,
            ILogger<ApiBridgeService> logger)
        {
            _requests = requests;
            _client = client;
            _identityMaps = identityMaps;
            _dsarStore = dsarStore;
            _webhookKeys = webhookKeys;
            _jobs = jobs;
            _dataSources = dataSources;
            _secretProtector = dataProtectionProvider.CreateProtector(SecretProtectorPurpose);
            _resultProtector = dataProtectionProvider.CreateProtector(ResultProtectorPurpose);
            _options = options.Value;
            var baseUrl = configuration["ApiBridge:PublicBaseUrl"]?.Trim().TrimEnd('/');
            _callbackUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl + ResultsPath;
            _maxWait = TimeSpan.FromDays(Math.Clamp(configuration.GetValue<int?>("ApiBridge:MaxWaitDays") ?? 7, 1, 60));
            _logger = logger;
        }

        // ------------------------------------------------------------------ compliance step

        public async Task<ApiBridgeStepOutcome> RunStepAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            CancellationToken ct)
        {
            var isDsar = job.JobType == ComplianceJobType.DsarExport;

            if (string.IsNullOrWhiteSpace(ds.ApiBridgeEndpointUrl) || string.IsNullOrWhiteSpace(ds.EncryptedApiBridgeSecret))
                return Failed(true, "API Bridge endpoint or signing secret is not set for this source. Set both, then retry the job.");

            // 1. A request is already out for this step: look at its answer.
            var existing = await _requests.GetLatestForStepAsync(step.Id, ct);
            if (existing != null)
            {
                switch (existing.Status)
                {
                    case ApiBridgeRequestStatus.Sent:
                        if (DateTime.UtcNow - existing.SentAtUtc <= _maxWait)
                            return new ApiBridgeStepOutcome(ApiBridgeStepState.Waiting, false, 0,
                                $"Sent to the source system on {existing.SentAtUtc:yyyy-MM-dd HH:mm} UTC; waiting for its result.");
                        existing.Status = ApiBridgeRequestStatus.Failed;
                        existing.ResultMessage = $"No answer within {_maxWait.TotalDays:0} days.";
                        existing.AnsweredAtUtc = DateTime.UtcNow;
                        await _requests.SaveChangesAsync(ct);
                        return Failed(false, $"The source system did not report a result within {_maxWait.TotalDays:0} days. Retry the job to send it again.");

                    case ApiBridgeRequestStatus.Completed:
                    case ApiBridgeRequestStatus.NotFound:
                        return await FinishAsync(job, step, ds, existing, ReadStoredData(existing), ct);

                    case ApiBridgeRequestStatus.Failed:
                        break; // a retry: send a new request below
                }
            }

            // 2. Which record(s) of this person live in this source.
            if (!job.DataPrincipalId.HasValue)
                return new ApiBridgeStepOutcome(ApiBridgeStepState.Completed, false, 0, "No person on this job; nothing was sent.");

            var keys = await _identityMaps.GetExternalKeysAsync(job.OrganizationId, job.DataPrincipalId.Value, ds.Id, ct);
            if (keys.Count == 0)
            {
                const string note = "This person has no key in this source, so nothing was sent. Link the key (Identity Links) if the person has records there.";
                if (isDsar) await SaveDsarAsync(job, step, ds, null, note, ct);
                return new ApiBridgeStepOutcome(ApiBridgeStepState.Completed, false, 0, note);
            }

            // 3. Record first, then send: if Kavach stops half-way, the requestId is known and the source can see a repeat.
            var request = new ApiBridgeRequest
            {
                OrganizationId = job.OrganizationId,
                DataSourceId = ds.Id,
                ComplianceJobId = job.Id,
                ComplianceJobStepId = step.Id,
                RequestType = isDsar ? ApiBridgeRequestType.DsarExport : ApiBridgeRequestType.Erasure
            };
            await _requests.AddAsync(request, ct);

            var secret = Encoding.UTF8.GetBytes(_secretProtector.Unprotect(ds.EncryptedApiBridgeSecret!));
            var call = await _client.SendAsync(ds.ApiBridgeEndpointUrl!, secret,
                new ApiBridgeOutboundRequest(request.Id, isDsar ? "dsar_export" : "erasure", ds.Id, job.Id, keys,
                    _callbackUrl, request.SentAtUtc), ct);

            if (call.Error != null)
            {
                request.Status = ApiBridgeRequestStatus.Failed;
                request.ResultMessage = Shorten(call.Error);
                request.AnsweredAtUtc = DateTime.UtcNow;
                await _requests.SaveChangesAsync(ct);
                return Failed(!call.Transient, call.Error);
            }

            if (call.HttpStatus == 202)
                return new ApiBridgeStepOutcome(ApiBridgeStepState.Waiting, false, 0,
                    "Sent to the source system; it will report the result later.");

            if (call.Payload == null || !TryApply(request, call.Payload))
            {
                request.Status = ApiBridgeRequestStatus.Failed;
                request.ResultMessage = "The source system's answer could not be read.";
                request.AnsweredAtUtc = DateTime.UtcNow;
                await _requests.SaveChangesAsync(ct);
                return Failed(true, "The source system answered, but not in the API Bridge format (status: completed, not_found or failed).");
            }

            await _requests.SaveChangesAsync(ct);
            return await FinishAsync(job, step, ds, request, call.Payload.Data, ct);
        }

        private async Task<ApiBridgeStepOutcome> FinishAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            ApiBridgeRequest request, ApiBridgeResultData? data, CancellationToken ct)
        {
            var isDsar = request.RequestType == ApiBridgeRequestType.DsarExport;

            if (request.Status == ApiBridgeRequestStatus.Failed)
                return Failed(false, "The source system reported a failure: " + (request.ResultMessage ?? "no reason given"));

            if (request.Status == ApiBridgeRequestStatus.NotFound)
            {
                const string note = "The source system has no record for this person.";
                if (isDsar) await SaveDsarAsync(job, step, ds, null, note, ct);
                return new ApiBridgeStepOutcome(ApiBridgeStepState.Completed, false, 0, note);
            }

            var rows = request.AffectedRecords;
            if (isDsar)
            {
                rows = await SaveDsarAsync(job, step, ds, data, request.ResultMessage, ct);
                if (request.EncryptedResultData != null)
                {
                    request.EncryptedResultData = null; // the DSAR store now holds it (encrypted); keep no second copy
                    await _requests.SaveChangesAsync(ct);
                }
            }

            var message = isDsar
                ? $"The source system returned {rows} record(s)."
                : $"The source system confirmed the erasure of {rows} record(s).";
            return new ApiBridgeStepOutcome(ApiBridgeStepState.Completed, false, rows, message);
        }

        private async Task<int> SaveDsarAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig ds,
            ApiBridgeResultData? data, string? note, CancellationToken ct)
        {
            var export = new DsarSourceExport
            {
                DataSourceId = ds.Id,
                SourceName = ds.SourceName,
                DbType = "API Bridge",
                ExportedAtUtc = DateTime.UtcNow
            };

            foreach (var table in data?.Tables ?? new List<ApiBridgeResultTable>())
            {
                var columns = table.Rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                export.Tables.Add(new DsarTableExport
                {
                    Title = string.IsNullOrWhiteSpace(table.Title) ? ds.SourceName : table.Title,
                    Columns = columns.Select(c => new DsarColumnInfo(c, null, null)).ToList(),
                    Rows = table.Rows
                });
            }
            if (!string.IsNullOrWhiteSpace(note)) export.Notes.Add(note!);
            export.Notes.Add("Provided by the source system through API Bridge (Kavach does not read this database itself).");

            await _dsarStore.SaveSourceAsync(job.OrganizationId, job.Id, step.Id, export, ct);
            return export.Tables.Sum(t => t.Rows.Count);
        }

        // ------------------------------------------------------------------ results webhook

        public async Task<WebhookBatchResult> ReceiveResultAsync(string keyId, string timestamp, string signature, byte[] rawBody,
            CancellationToken ct)
        {
            var provider = await _webhookKeys.ResolveAsync(keyId, ct);
            if (provider == null) return Fail(401, "Invalid provider key or signature.");

            var fresh = WebhookSignature.IsFresh(timestamp, _options.WebhookMaxClockSkewSeconds, out var wellFormed);
            if (!wellFormed) return Fail(401, "X-Kavach-Timestamp (Unix seconds) is missing or invalid.");
            if (!WebhookSignature.Verify(provider.SecretBytes, timestamp, rawBody, signature))
                return Fail(401, "Invalid provider key or signature.");
            if (!fresh) return Fail(401, "The request is too old, or the sender's clock is wrong. Sign it again with the current time.");

            ApiBridgeResultPayload? payload;
            try { payload = JsonSerializer.Deserialize<ApiBridgeResultPayload>(rawBody, Json); }
            catch (JsonException) { return Fail(400, "The request body is not valid JSON."); }
            if (payload == null || payload.RequestId == Guid.Empty) return Fail(400, "requestId is required.");

            var request = await _requests.GetByIdAsync(payload.RequestId, provider.Credential.OrganizationId, ct);
            // A key may only answer requests that Kavach sent to its own source.
            if (request == null || request.DataSourceId != provider.Credential.DataSourceId)
                return Fail(404, "Request not found.");

            if (request.Status != ApiBridgeRequestStatus.Sent)
                return new WebhookBatchResult(200, new { success = true, status = "AlreadyRecorded" });

            if (!TryApply(request, payload))
                return Fail(400, "status must be completed, not_found or failed.");

            if (request.RequestType == ApiBridgeRequestType.DsarExport && request.Status == ApiBridgeRequestStatus.Completed && payload.Data != null)
                request.EncryptedResultData = _resultProtector.Protect(JsonSerializer.Serialize(payload.Data, Json));

            await _requests.SaveChangesAsync(ct);
            await _jobs.WakeAsync(request.ComplianceJobId, request.OrganizationId, ct);
            _logger.LogInformation("API Bridge result {Status} recorded for request {RequestId}.", request.Status, request.Id);
            return new WebhookBatchResult(200, new { success = true, status = "Recorded" });
        }

        // ------------------------------------------------------------------ outbound secret

        public async Task<ApiBridgeSecretResponse> RotateSecretAsync(Guid organizationId, Guid dataSourceId, CancellationToken ct)
        {
            var ds = await _dataSources.GetByIdAsync(dataSourceId, organizationId, ct)
                ?? throw new KeyNotFoundException("Data source not found.");
            if (ds.ConnectionMode != ConnectorModes.ApiBridge)
                throw new ArgumentException("A signing secret is only needed for API Bridge sources.");

            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            ds.EncryptedApiBridgeSecret = _secretProtector.Protect(secret);
            ds.UpdatedAtUtc = DateTime.UtcNow;
            await _dataSources.UpdateAsync(ds, ct);

            return new ApiBridgeSecretResponse(ds.Id, secret,
                "Give this secret to the source system now. Kavach signs every erasure and DSAR request with it. It is shown only once.");
        }

        // ------------------------------------------------------------------ helpers

        private static bool TryApply(ApiBridgeRequest request, ApiBridgeResultPayload payload)
        {
            var status = payload.Status?.Trim().ToLowerInvariant();
            request.Status = status switch
            {
                "completed" => ApiBridgeRequestStatus.Completed,
                "not_found" => ApiBridgeRequestStatus.NotFound,
                "failed" => ApiBridgeRequestStatus.Failed,
                _ => request.Status
            };
            if (status is not ("completed" or "not_found" or "failed")) return false;

            request.AffectedRecords = Math.Max(0, payload.AffectedRecords);
            request.ResultMessage = payload.Message == null ? null : Shorten(payload.Message);
            request.AnsweredAtUtc = DateTime.UtcNow;
            return true;
        }

        private ApiBridgeResultData? ReadStoredData(ApiBridgeRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.EncryptedResultData)) return null;
            try
            {
                return JsonSerializer.Deserialize<ApiBridgeResultData>(_resultProtector.Unprotect(request.EncryptedResultData), Json);
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                _logger.LogError(ex, "Stored API Bridge result of request {RequestId} could not be read.", request.Id);
                return null;
            }
        }

        private static ApiBridgeStepOutcome Failed(bool permanent, string message) =>
            new(ApiBridgeStepState.Failed, permanent, 0, (permanent ? "[permanent] " : string.Empty) + message);

        private static WebhookBatchResult Fail(int statusCode, string message) => new(statusCode, new { success = false, message });

        private static string Shorten(string value) => value.Length <= 1000 ? value : value[..1000];
    }
}
