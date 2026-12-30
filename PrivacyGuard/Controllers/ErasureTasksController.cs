using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.Security.Claims;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Erasure tasks for system owners (Direct DB sources). Kavach found the person's data with the read-only login;
    /// the owner masks or clears it in their own system and marks the task done; Kavach reads again to check.
    /// Kavach itself never changes the organisation's database.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ErasureTasksController : ControllerBase
    {
        private readonly IErasureTaskService _tasks;
        private readonly IAccessScopeService _scope;

        public ErasureTasksController(IErasureTaskService tasks, IAccessScopeService scope)
        {
            _tasks = tasks;
            _scope = scope;
        }

        // Branch users see only tasks for people in their branch.
        private async Task<bool> MaySeeTaskAsync(Guid orgId, Guid stepId, CancellationToken ct) =>
            await _scope.CanSeeAsync(orgId, await _scope.GetBranchScopeAsync(User), ScopedRecordKind.ErasureTask, stepId, ct);

        // GET /api/ErasureTasks?open=true&page=1&pageSize=20  -> { items, totalCount, page, pageSize, totalPages }
        [HttpGet]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> List([FromQuery] bool open = true, [FromQuery] int? page = null, [FromQuery] int? pageSize = null,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrg(out var orgId)) return Unauthorized();
                return Ok(await _tasks.ListAsync(orgId, open, page, pageSize, await _scope.GetBranchScopeAsync(User), ct));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // GET /api/ErasureTasks/{stepId}: what to do, table by table, with the person's keys in that system.
        [HttpGet("{stepId:guid}")]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> Get(Guid stepId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrg(out var orgId)) return Unauthorized();
                if (!await MaySeeTaskAsync(orgId, stepId, ct)) return NotFound(new { message = "Erasure task not found." });
                var task = await _tasks.GetAsync(orgId, stepId, ct);
                return task == null ? NotFound(new { message = "Erasure task not found." }) : Ok(task);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // POST /api/ErasureTasks/{stepId}/check: read the source again (read-only) and say what is still there.
        [HttpPost("{stepId:guid}/check")]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> Check(Guid stepId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrg(out var orgId)) return Unauthorized();
                if (!await MaySeeTaskAsync(orgId, stepId, ct)) return NotFound(new { message = "Erasure task not found." });
                var result = await _tasks.CheckAsync(orgId, stepId, ct);
                return result == null ? NotFound(new { message = "Erasure task not found." }) : Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // POST /api/ErasureTasks/{stepId}/done  body: { "note": "...", "confirmWithoutCheck": false }
        // Completed only when Kavach's check finds none of the old values, or when the owner confirms without a check
        // (a note is then required). The answer says what is still there when it is not completed.
        [HttpPost("{stepId:guid}/done")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> Done(Guid stepId, [FromBody] ErasureTaskDoneRequest? body, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrg(out var orgId)) return Unauthorized();
                Guid? userId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
                if (!await MaySeeTaskAsync(orgId, stepId, ct)) return NotFound(new { message = "Erasure task not found." });

                try
                {
                    var result = await _tasks.MarkDoneAsync(orgId, stepId, userId, body ?? new ErasureTaskDoneRequest(null), ct);
                    return result == null ? NotFound(new { message = "Erasure task not found." }) : Ok(result);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        private bool TryGetOrg(out Guid organizationId) =>
            Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId);
    }
}
