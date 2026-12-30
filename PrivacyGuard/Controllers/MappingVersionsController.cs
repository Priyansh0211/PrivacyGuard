using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Step 4 of the Direct DB connector: mapping versions and DPO approval.
    /// An admin submits the live mappings as a version; a different approver (Mapping.Approve) approves it;
    /// erasure jobs run only on the approved version.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class MappingVersionsController : ControllerBase
    {
        private readonly IMappingVersionService _service;

        public MappingVersionsController(IMappingVersionService service)
        {
            _service = service;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            return Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId);
        }

        private bool TryGetUserId(out Guid userId)
        {
            userId = Guid.Empty;
            return Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
        }

        private IActionResult MissingOrg() => BadRequest(new { message = "OrganizationId claim missing in token." });

        private IActionResult MissingUser() => BadRequest(new { message = "A valid UserId claim is required." });

        /// <summary>
        /// The approver's inbox: every version in the organization that waits for a decision, oldest first.
        /// canApprove is false for versions the caller submitted themselves (unless self-approval is on).
        /// </summary>
        [HttpGet("pending")]
        [HasPermission("Mapping.Approve")]
        public async Task<IActionResult> ListPending(CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (!TryGetUserId(out var userId)) return MissingUser();
                return await Run(async () => Ok(await _service.ListPendingAsync(orgId, userId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Approved and pending version of a source, and whether live mappings have unsubmitted changes.</summary>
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

        /// <summary>Version history of a source, newest first (no snapshots).</summary>
        [HttpGet("datasource/{dataSourceId:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> List(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.ListAsync(orgId, dataSourceId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>One version with its snapshot, what changed since the last approved version, and warnings.</summary>
        [HttpGet("{id:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.GetAsync(orgId, id, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Freeze the live mappings as a new version and send it to the approver.</summary>
        [HttpPost("datasource/{dataSourceId:guid}/submit")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Submit(Guid dataSourceId, [FromBody] SubmitMappingVersionRequest? request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (!TryGetUserId(out var userId)) return MissingUser();

                return await Run(async () =>
                {
                    var result = await _service.SubmitAsync(orgId, dataSourceId, userId, request?.Note, ct);
                    return result.Submitted
                        ? Ok(result)
                        : UnprocessableEntity(new
                        {
                            message = "The mappings cannot be submitted yet. Fix the listed problems first.",
                            errors = result.Errors,
                            warnings = result.Warnings
                        });
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/withdraw")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Withdraw(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (!TryGetUserId(out var userId)) return MissingUser();

                return await Run(async () =>
                {
                    var result = await _service.WithdrawAsync(orgId, id, userId, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>DPO approves. The submitter cannot approve their own version.</summary>
        [HttpPost("{id:guid}/approve")]
        [HasPermission("Mapping.Approve")]
        public async Task<IActionResult> Approve(Guid id, [FromBody] ApproveMappingVersionRequest? request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (!TryGetUserId(out var userId)) return MissingUser();

                return await Run(async () =>
                {
                    var result = await _service.ApproveAsync(orgId, id, userId, request?.Note, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/reject")]
        [HasPermission("Mapping.Approve")]
        public async Task<IActionResult> Reject(Guid id, [FromBody] RejectMappingVersionRequest? request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (!TryGetUserId(out var userId)) return MissingUser();

                return await Run(async () =>
                {
                    var result = await _service.RejectAsync(orgId, id, userId, request?.Reason, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Maps service exceptions to HTTP codes. Messages are written by Kavach, never raw driver text.</summary>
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
            catch (InvalidOperationException ex)
            {
                return UnprocessableEntity(new { message = ex.Message });
            }
        }
    }
}
