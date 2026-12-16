using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Step 8: find a principal's key in each external source by e-mail/phone, and confirm the right one.
    /// Discovery never links anything; only confirm does.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class IdentityLinkingController : ControllerBase
    {
        private readonly IIdentityLinkingService _service;

        public IdentityLinkingController(IIdentityLinkingService service)
        {
            _service = service;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            return Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId);
        }

        private IActionResult MissingOrg() => BadRequest(new { message = "OrganizationId claim missing in token." });

        /// <summary>
        /// Search every active external source (or only dataSourceId) for this principal's e-mail and phone.
        /// Each match comes with a masked key and a CandidateToken (valid 30 minutes) to confirm it.
        /// </summary>
        [HttpPost("principal/{dataPrincipalId:guid}/discover")]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> Discover(Guid dataPrincipalId, [FromQuery] Guid? dataSourceId, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
            return await Run(async () => Ok(await _service.DiscoverAsync(orgId, dataPrincipalId, dataSourceId, ct)));
        }

        /// <summary>Link the key of one candidate from a discovery result.</summary>
        [HttpPost("confirm")]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> Confirm([FromBody] ConfirmIdentityLinkRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
            return await Run(async () => Ok(await _service.ConfirmAsync(orgId, request, ct)));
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
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }
    }
}
