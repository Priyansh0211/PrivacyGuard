using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Step 5 of the Direct DB connector: scheduled re-scan of a source and drift findings against the
    /// approved mapping version. The background worker does the scheduled runs; this controller shows
    /// their state, lets a person run one now, and lets them acknowledge warnings.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class SchemaSyncController : ControllerBase
    {
        private readonly ISchemaSyncService _service;
        private readonly IErasureGateService _erasureGate;

        public SchemaSyncController(ISchemaSyncService service, IErasureGateService erasureGate)
        {
            _service = service;
            _erasureGate = erasureGate;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            return Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId);
        }

        private Guid? CurrentUserId =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult MissingOrg() => BadRequest(new { message = "OrganizationId claim missing in token." });

        /// <summary>Sync settings, last run, and how many drift findings are open. ErasureBlocked is true while a blocking one is open.</summary>
        [HttpGet("datasource/{dataSourceId:guid}/status")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetStatus(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.GetStatusAsync(orgId, dataSourceId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Sync now: re-scan tables, refresh suggestions (no row values are read) and check for drift.</summary>
        [HttpPost("datasource/{dataSourceId:guid}/run")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> RunNow(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                    Ok(await _service.SyncAsync(orgId, dataSourceId, SyncTrigger.Manual, CurrentUserId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Switch scheduled sync on or off for one source, and set how many hours lie between runs (empty = server default).</summary>
        [HttpPut("datasource/{dataSourceId:guid}/settings")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> UpdateSettings(
            Guid dataSourceId, [FromBody] UpdateSyncSettingsRequest request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.UpdateSettingsAsync(orgId, dataSourceId, request, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Recent sync runs of a source, newest first.</summary>
        [HttpGet("datasource/{dataSourceId:guid}/runs")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> ListRuns(Guid dataSourceId, [FromQuery] int take = 20, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.ListRunsAsync(orgId, dataSourceId, take, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Drift findings of a source: blocking first, then warnings. Resolved ones only with includeResolved=true.</summary>
        [HttpGet("datasource/{dataSourceId:guid}/drift")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetDrift(
            Guid dataSourceId, [FromQuery] bool includeResolved = false, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.GetDriftAsync(orgId, dataSourceId, includeResolved, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// Step 6: is this source ready for erasure right now? Checks the approved mapping version, open blocking
        /// drift findings, and reads the live column list (metadata only). Ready=false comes with the reasons.
        /// </summary>
        [HttpGet("datasource/{dataSourceId:guid}/erasure-readiness")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetErasureReadiness(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _erasureGate.GetReadinessAsync(orgId, dataSourceId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Mark a warning as seen (a short note is required). Blocking findings cannot be acknowledged.</summary>
        [HttpPost("drift/{findingId:guid}/acknowledge")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Acknowledge(
            Guid findingId, [FromBody] AcknowledgeDriftRequest request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.AcknowledgeAsync(orgId, findingId, CurrentUserId, request.Note, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
        {
            try
            {
                return await action();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (SyncAlreadyRunningException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return UnprocessableEntity(new { message = ex.Message });
            }
        }
    }
}
