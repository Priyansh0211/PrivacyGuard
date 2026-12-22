using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Controllers
{
    /// <summary>Admin side of ingestion: start a Direct DB load, watch jobs, read quarantined rows, manage webhook credentials.</summary>
    [Route("api/ingestion")]
    [ApiController]
    [Authorize]
    public sealed class IngestionController : ControllerBase
    {
        private readonly IDirectDbIngestionService _directDb;
        private readonly IIngestionJobService _jobs;
        private readonly IProviderCredentialService _credentials;
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IngestionRuntime _runtime;

        public IngestionController(
            IDirectDbIngestionService directDb,
            IIngestionJobService jobs,
            IProviderCredentialService credentials,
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
        public IActionResult Status() => Ok(new IngestionStatusResponse(
            _runtime.Ready, _runtime.NotReadyReason, _pipeline.BufferedChunks,
            _runtime.Options.ChunkSize, _runtime.Options.ChannelCapacity));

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

            return Ok(new IngestionFailuresResponse(job.JobId, job.TotalFailed, await _jobs.GetFailuresAsync(id, page, pageSize, ct)));
        }

        // ---------------------------------------------------------------- webhook credentials

        [HttpPost("provider-credentials")]
        [HasPermission("Ingestion.Manage")]
        public async Task<IActionResult> CreateCredential([FromBody] CreateProviderCredentialDto dto, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId);

            DateTime? expires = dto.ExpiresInDays is > 0 ? DateTime.UtcNow.AddDays(dto.ExpiresInDays.Value) : null;
            if (dto.DataSourceId == Guid.Empty) return BadRequest(new { Error = "dataSourceId is required." });
            (ProviderCredential credential, string secret) created;
            try
            {
                created = await _credentials.CreateAsync(orgId, dto.DataSourceId, dto.OrgUnitId, dto.Name, expires,
                    userId == Guid.Empty ? null : userId, ct);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }
            var (credential, secret) = created;

            return Ok(new ProviderCredentialCreatedResponse(
                credential.Id, credential.Name, credential.KeyId, credential.DataSourceId, secret, credential.ExpiresAtUtc,
                "Store the signing secret now. It is shown only once and cannot be retrieved later."));
        }

        [HttpGet("provider-credentials")]
        [HasPermission("Ingestion.View")]
        public async Task<IActionResult> ListCredentials(CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return Unauthorized();
            var list = await _credentials.ListAsync(orgId, ct);
            return Ok(list.Select(c => new ProviderCredentialResponse(
                c.Id, c.Name, c.KeyId, c.DataSourceId, c.DataSource?.SourceName, c.OrgUnitId, c.IsActive,
                c.ExpiresAtUtc, c.CreatedAtUtc, c.LastUsedAtUtc)));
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
