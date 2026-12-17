using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Ingestion;

namespace PrivacyGuard.Controllers
{
    public sealed class StartDirectDbIngestionDto
    {
        public Guid DataSourceId { get; set; }
        public string? SchemaName { get; set; }
        public string? TableName { get; set; }
        public Guid? OrgUnitId { get; set; }
    }

    public sealed class CreateProviderCredentialDto
    {
        public string Name { get; set; } = string.Empty;
        public Guid? OrgUnitId { get; set; }
        public int? ExpiresInDays { get; set; }
    }

    /// <summary>Admin side of ingestion: start a Direct DB load, watch jobs, read quarantined rows, manage webhook credentials.</summary>
    [Route("api/ingestion")]
    [ApiController]
    [Authorize]
    public sealed class IngestionController : ControllerBase
    {
        private readonly IDirectDbIngestionService _directDb;
        private readonly IIngestionJobStore _jobs;
        private readonly IProviderCredentialStore _credentials;
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IngestionRuntime _runtime;

        public IngestionController(
            IDirectDbIngestionService directDb,
            IIngestionJobStore jobs,
            IProviderCredentialStore credentials,
            IChunkIngestionPipeline pipeline,
            IngestionRuntime runtime)
        {
            _directDb = directDb;
            _jobs = jobs;
            _credentials = credentials;
            _pipeline = pipeline;
            _runtime = runtime;
        }

        private bool TryGetOrganizationId(out Guid organizationId) =>
            Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId);

        [HttpGet("status")]
        [HasPermission("Ingestion.View")]
        public IActionResult Status() => Ok(new
        {
            ready = _runtime.Ready,
            reason = _runtime.NotReadyReason,
            bufferedChunks = _pipeline.BufferedChunks,
            chunkSize = _runtime.Options.ChunkSize,
            channelCapacity = _runtime.Options.ChannelCapacity
        });

        [HttpPost("direct-db/start")]
        [HasPermission("Ingestion.Manage")]
        public async Task<IActionResult> StartDirectDb([FromBody] StartDirectDbIngestionDto dto, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            if (dto.DataSourceId == Guid.Empty) return BadRequest(new { Error = "dataSourceId is required." });

            if (dto.OrgUnitId.HasValue && !await _credentials.OrgUnitExistsAsync(dto.OrgUnitId.Value, orgId, ct))
                return BadRequest(new { Error = "The branch does not exist in this organisation." });

            try
            {
                var job = await _directDb.StartAsync(orgId, dto.DataSourceId, dto.SchemaName, dto.TableName, dto.OrgUnitId, ct);
                return Accepted(job);
            }
            catch (IngestionNotReadyException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { Error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpGet("jobs")]
        [HasPermission("Ingestion.View")]
        public async Task<IActionResult> ListJobs([FromQuery] int take = 50, CancellationToken ct = default)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            try
            {
                return Ok(await _jobs.GetRecentJobsAsync(orgId, take, ct));
            }
            catch (IngestionNotReadyException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { Error = ex.Message });
            }
        }

        [HttpGet("jobs/{id:guid}")]
        [HasPermission("Ingestion.View")]
        public async Task<IActionResult> GetJob(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            var job = await _jobs.GetJobAsync(id, ct);
            return job == null || job.OrganizationId != orgId ? NotFound(new { Error = "Job not found." }) : Ok(job);
        }

        [HttpGet("jobs/{id:guid}/failures")]
        [HasPermission("Ingestion.View")]
        public async Task<IActionResult> GetFailures(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            var job = await _jobs.GetJobAsync(id, ct);
            if (job == null || job.OrganizationId != orgId) return NotFound(new { Error = "Job not found." });

            return Ok(new { job.JobId, job.TotalFailed, rows = await _jobs.GetFailuresAsync(id, page, pageSize, ct) });
        }

        // ---------------------------------------------------------------- webhook credentials

        [HttpPost("provider-credentials")]
        [HasPermission("Ingestion.Manage")]
        public async Task<IActionResult> CreateCredential([FromBody] CreateProviderCredentialDto dto, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId);

            DateTime? expires = dto.ExpiresInDays is > 0 ? DateTime.UtcNow.AddDays(dto.ExpiresInDays.Value) : null;
            var (credential, secret) = await _credentials.CreateAsync(orgId, dto.OrgUnitId, dto.Name, expires,
                userId == Guid.Empty ? null : userId, ct);

            return Ok(new
            {
                credential.Id,
                credential.Name,
                providerKey = credential.KeyId,
                signingSecret = secret,
                credential.ExpiresAtUtc,
                note = "Store the signing secret now. It is shown only once and cannot be retrieved later."
            });
        }

        [HttpGet("provider-credentials")]
        [HasPermission("Ingestion.View")]
        public async Task<IActionResult> ListCredentials(CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            var list = await _credentials.ListAsync(orgId, ct);
            return Ok(list.Select(c => new
            {
                c.Id, c.Name, providerKey = c.KeyId, c.OrgUnitId, c.IsActive, c.ExpiresAtUtc, c.CreatedAtUtc, c.LastUsedAtUtc
            }));
        }

        [HttpDelete("provider-credentials/{id:guid}")]
        [HasPermission("Ingestion.Manage")]
        public async Task<IActionResult> RevokeCredential(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            return await _credentials.RevokeAsync(id, orgId, ct) ? NoContent() : NotFound(new { Error = "Credential not found." });
        }
    }
}
