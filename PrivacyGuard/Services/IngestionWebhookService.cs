using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Webhook channel: checks the provider key and the HMAC of the raw body, reads the JSON (gzip allowed), cuts the
    /// records into chunks and answers only after they are durable in the staging database.
    /// </summary>
    public sealed class IngestionWebhookService : IIngestionWebhookService
    {
        public const int MaxBodyBytes = 25 * 1024 * 1024;
        private const int MaxDecompressedBytes = 60 * 1024 * 1024;
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private static readonly byte[] DummyKey = RandomNumberGenerator.GetBytes(32);

        private readonly IProviderCredentialService _credentials;
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IIngestionJobService _jobs;
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<IngestionWebhookService> _logger;

        public IngestionWebhookService(
            IProviderCredentialService credentials,
            IChunkIngestionPipeline pipeline,
            IIngestionJobService jobs,
            IngestionRuntime runtime,
            ILogger<IngestionWebhookService> logger)
        {
            _credentials = credentials;
            _pipeline = pipeline;
            _jobs = jobs;
            _runtime = runtime;
            _logger = logger;
        }

        public async Task<WebhookBatchResult> ReceiveBatchAsync(string keyId, string timestamp, string signature,
            string contentEncoding, byte[] rawBody, CancellationToken ct)
        {
            // ---- 1. who is calling, is the body untouched, and is it fresh? (raw bytes, before anything is parsed)
            // Signed text = "<X-Kavach-Timestamp>." + body. The time is inside the signature, so a captured request
            // cannot be sent again later (replay): after the allowed clock skew it is refused.
            var provider = await _credentials.ResolveAsync(keyId, ct);
            if (provider == null)
            {
                _ = HMACSHA256.HashData(DummyKey, rawBody); // same work for unknown keys: no timing hint
                return Fail(StatusCodes.Status401Unauthorized, "Invalid provider key or signature.");
            }

            var fresh = WebhookSignature.IsFresh(timestamp, _runtime.Options.WebhookMaxClockSkewSeconds, out var wellFormed);
            if (!wellFormed)
                return Fail(StatusCodes.Status401Unauthorized, "X-Kavach-Timestamp (Unix seconds) is missing or invalid.");

            if (!WebhookSignature.Verify(provider.SecretBytes, timestamp, rawBody, signature))
                return Fail(StatusCodes.Status401Unauthorized, "Invalid provider key or signature.");

            if (!fresh)
                return Fail(StatusCodes.Status401Unauthorized,
                    $"The request is too old, or the sender's clock is wrong (allowed difference: {_runtime.Options.WebhookMaxClockSkewSeconds} seconds). Sign it again with the current time.");

            // ---- 2. read the JSON (gzip allowed)
            WebhookBatchRequest? request;
            try
            {
                var json = contentEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase)
                    ? Decompress(rawBody)
                    : rawBody;
                request = JsonSerializer.Deserialize<WebhookBatchRequest>(json, JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
            {
                return Fail(StatusCodes.Status400BadRequest, "The request body is not valid JSON.");
            }

            if (request == null) return Fail(StatusCodes.Status400BadRequest, "The request body is empty.");

            var records = request.Records ?? new List<IngestionRow>();
            if (records.Count > _runtime.Options.MaxWebhookRecords)
                return Fail(StatusCodes.Status400BadRequest, $"At most {_runtime.Options.MaxWebhookRecords} records per request.");
            if (records.Count == 0 && !(request.IsFinalBatch && request.JobId.HasValue))
                return Fail(StatusCodes.Status400BadRequest, "records must not be empty.");

            var organizationId = provider.Credential.OrganizationId;
            var orgUnitId = provider.Credential.OrgUnitId;
            var dataSourceId = provider.Credential.DataSourceId;

            // ---- 3. the job this batch belongs to
            var createdJob = false;
            var jobId = Guid.Empty;
            try
            {
                if (request.JobId.HasValue)
                {
                    var existing = await _jobs.GetJobAsync(request.JobId.Value, ct);
                    // A key may only continue jobs of its own data source.
                    if (existing == null || existing.OrganizationId != organizationId || existing.DataSourceId != dataSourceId)
                        return Fail(StatusCodes.Status404NotFound, "Job not found.");
                    if (existing.Status != IngestionJobStatus.Running || existing.AllChunksReceived)
                        return Fail(StatusCodes.Status409Conflict, "This job is already closed.");
                    jobId = existing.JobId;
                }
                else
                {
                    var source = string.IsNullOrWhiteSpace(request.SourceSystem) ? provider.Credential.Name : request.SourceSystem!;
                    // The job carries the data source: the reader then links every key to this source (PrincipalIdentityMap).
                    jobId = await _jobs.CreateJobAsync(organizationId, orgUnitId, source, IngestionChannels.Webhook, dataSourceId, null, ct);
                    createdJob = true;
                }

                // ---- 4. cut into chunks, stage them, answer only when they are on disk
                var chunkSize = Math.Max(1, _runtime.Options.ChunkSize);
                var batchId = request.BatchId ?? Guid.NewGuid();
                var chunks = new List<IngestionChunk>();
                for (var i = 0; i * chunkSize < records.Count; i++)
                {
                    chunks.Add(new IngestionChunk
                    {
                        JobId = jobId,
                        ChunkId = DeterministicChunkId(organizationId, batchId, i),
                        OrganizationId = organizationId,
                        OrgUnitId = orgUnitId,
                        Rows = records.Skip(i * chunkSize).Take(chunkSize).ToList()
                    });
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(_runtime.Options.PersistTimeoutSeconds * Math.Max(1, chunks.Count)));

                foreach (var chunk in chunks)
                    await _pipeline.EnqueueChunkAsync(chunk, timeout.Token);

                await Task.WhenAll(chunks.Select(c => c.PersistedTask)).WaitAsync(timeout.Token);

                if (request.IsFinalBatch)
                {
                    await _jobs.MarkAllChunksReceivedAsync(jobId, ct);
                    await _jobs.TryCompleteAsync(jobId, ct);
                }

                return new WebhookBatchResult(StatusCodes.Status202Accepted,
                    new WebhookBatchAccepted(true, "Accepted", jobId, chunks.Select(c => c.ChunkId).ToList(), records.Count));
            }
            catch (IngestionNotReadyException ex)
            {
                await AbandonNewJobAsync(createdJob ? jobId : null, ex.Message);
                return Unavailable(ex.Message);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Our own timeout: the pipeline is saturated. Nothing was acknowledged, so the sender must retry.
                await AbandonNewJobAsync(createdJob ? jobId : null, "Timed out while staging the first batch.");
                return Unavailable("The server is busy. Retry the same batch shortly.");
            }
            catch (OperationCanceledException)
            {
                throw; // the caller went away
            }
            catch (IngestionPermanentException ex)
            {
                await AbandonNewJobAsync(createdJob ? jobId : null, ex.Message);
                return Fail(StatusCodes.Status400BadRequest, ex.Message);
            }
        }

        // A job opened by this very request and never fed would stay "Running" forever: close it. The sender retries without a JobId.
        private async Task AbandonNewJobAsync(Guid? jobId, string reason)
        {
            if (jobId == null || jobId == Guid.Empty) return;
            try
            {
                await _jobs.FailJobAsync(jobId.Value, "First batch was not accepted: " + reason, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not close the unused ingestion job {JobId}.", jobId);
            }
        }

        private static WebhookBatchResult Unavailable(string message) =>
            new(StatusCodes.Status503ServiceUnavailable, new { success = false, message }, RetryAfterSeconds: 5);

        private static WebhookBatchResult Fail(int statusCode, string message) =>
            new(statusCode, new { success = false, message });

        private static byte[] Decompress(byte[] compressed)
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > MaxDecompressedBytes)
                    throw new InvalidDataException("Decompressed body is too large.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }

        /// <summary>Same organisation + same BatchId + same position always gives the same ChunkId, so a retry is recognised.</summary>
        private static Guid DeterministicChunkId(Guid organizationId, Guid batchId, int index)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{organizationId:N}:{batchId:N}:{index}"));
            return new Guid(hash.AsSpan(0, 16));
        }
    }
}
