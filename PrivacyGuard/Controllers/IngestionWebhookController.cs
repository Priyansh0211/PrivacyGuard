using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Ingestion;

namespace PrivacyGuard.Controllers
{
    public sealed class WebhookBatchRequest
    {
        /// <summary>Empty on the first batch of a load: Kavach opens a job and returns its id. Send that id on the next batches.</summary>
        public Guid? JobId { get; set; }

        /// <summary>Your own id for this batch. Sending the same id again is safe (no duplicate rows, no double count).</summary>
        public Guid? BatchId { get; set; }

        public string? SourceSystem { get; set; }

        /// <summary>true on the last batch of the load; the job then finishes once everything is merged.</summary>
        public bool IsFinalBatch { get; set; }

        public List<IngestionRow>? Records { get; set; }
    }

    /// <summary>
    /// Channel 2 (and the receiving side of channel 3, the on-prem agent): signed batches pushed by an external system.
    /// The answer 202 is only sent after the rows are durably staged on disk.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    public sealed class IngestionWebhookController : ControllerBase
    {
        private const int MaxBodyBytes = 25 * 1024 * 1024;
        private const int MaxDecompressedBytes = 60 * 1024 * 1024;
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private static readonly byte[] DummyKey = RandomNumberGenerator.GetBytes(32);

        private readonly IProviderCredentialStore _credentials;
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IIngestionJobStore _jobs;
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<IngestionWebhookController> _logger;

        public IngestionWebhookController(
            IProviderCredentialStore credentials,
            IChunkIngestionPipeline pipeline,
            IIngestionJobStore jobs,
            IngestionRuntime runtime,
            ILogger<IngestionWebhookController> logger)
        {
            _credentials = credentials;
            _pipeline = pipeline;
            _jobs = jobs;
            _runtime = runtime;
            _logger = logger;
        }

        [HttpPost("api/v1/webhooks/data-principals/batch")]
        [HttpPost("api/v1/webhooks/dataprincipals")]
        [RequestSizeLimit(MaxBodyBytes)]
        public async Task<IActionResult> Batch(CancellationToken ct)
        {
            // ---- 1. who is calling, and is the body untouched? (checked on the raw bytes, before anything is parsed)
            var keyId = Request.Headers["X-Provider-Key"].ToString();
            var signature = Request.Headers["X-Kavach-Signature"].ToString();

            using var buffer = new MemoryStream();
            await Request.Body.CopyToAsync(buffer, ct);
            var rawBody = buffer.ToArray();

            var provider = await _credentials.ResolveAsync(keyId, ct);
            if (provider == null)
            {
                _ = HMACSHA256.HashData(DummyKey, rawBody); // same work for unknown keys: no timing hint
                return Unauthorized(new { success = false, message = "Invalid provider key or signature." });
            }

            if (!SignatureMatches(provider.SecretBytes, rawBody, signature))
                return Unauthorized(new { success = false, message = "Invalid provider key or signature." });

            // ---- 2. read the JSON (gzip allowed: the agent compresses)
            WebhookBatchRequest? request;
            try
            {
                var json = Request.Headers.ContentEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase)
                    ? Decompress(rawBody)
                    : rawBody;
                request = JsonSerializer.Deserialize<WebhookBatchRequest>(json, JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = "The request body is not valid JSON." });
            }

            if (request == null) return BadRequest(new { success = false, message = "The request body is empty." });

            var records = request.Records ?? new List<IngestionRow>();
            if (records.Count > _runtime.Options.MaxWebhookRecords)
                return BadRequest(new { success = false, message = $"At most {_runtime.Options.MaxWebhookRecords} records per request." });
            if (records.Count == 0 && !(request.IsFinalBatch && request.JobId.HasValue))
                return BadRequest(new { success = false, message = "records must not be empty." });

            var organizationId = provider.Credential.OrganizationId;
            var orgUnitId = provider.Credential.OrgUnitId;

            // ---- 3. the job this batch belongs to
            var createdJob = false;
            var jobId = Guid.Empty;
            try
            {
                if (request.JobId.HasValue)
                {
                    var existing = await _jobs.GetJobAsync(request.JobId.Value, ct);
                    if (existing == null || existing.OrganizationId != organizationId)
                        return NotFound(new { success = false, message = "Job not found." });
                    if (existing.Status != IngestionJobStatus.Running || existing.AllChunksReceived)
                        return Conflict(new { success = false, message = "This job is already closed." });
                    jobId = existing.JobId;
                }
                else
                {
                    var source = string.IsNullOrWhiteSpace(request.SourceSystem) ? provider.Credential.Name : request.SourceSystem!;
                    jobId = await _jobs.CreateJobAsync(organizationId, orgUnitId, source, IngestionChannels.Webhook, null, null, ct);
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

                return Accepted(new
                {
                    success = true,
                    status = "Accepted",
                    jobId,
                    chunkIds = chunks.Select(c => c.ChunkId).ToList(),
                    received = records.Count
                });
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
                return BadRequest(new { success = false, message = ex.Message });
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

        private ObjectResult Unavailable(string message)
        {
            Response.Headers["Retry-After"] = "5";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, message });
        }

        private static bool SignatureMatches(byte[] secret, byte[] body, string headerValue)
        {
            if (string.IsNullOrWhiteSpace(headerValue)) return false;
            var hex = headerValue.Trim();
            if (hex.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(7);

            byte[] provided;
            try { provided = Convert.FromHexString(hex); }
            catch (FormatException) { return false; }

            var expected = HMACSHA256.HashData(secret, body);
            return CryptographicOperations.FixedTimeEquals(expected, provided);
        }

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
