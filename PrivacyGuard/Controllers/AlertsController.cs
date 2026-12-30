using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class AlertsController : ControllerBase
    {
        private readonly IAlertFeedService _alertFeedService;
        private readonly IAccessScopeService _scope;

        public AlertsController(IAlertFeedService alertFeedService, IAccessScopeService scope)
        {
            _alertFeedService = alertFeedService;
            _scope = scope;
        }

        // GET /api/Alerts/admin?take=20
        // Open grievances, open breaches, DPIAs waiting for review and people due for erasure.
        // Each section needs its own view permission; a section the caller may not see comes back as null.
        [HttpGet("admin")]
        public async Task<IActionResult> GetAdminFeed([FromQuery] int take = 20, CancellationToken cancellationToken = default)
        {
            try
            {
                var orgIdClaim = User.FindFirst("OrganizationId")?.Value;
                if (string.IsNullOrEmpty(orgIdClaim) || !Guid.TryParse(orgIdClaim, out var organizationId))
                    return Unauthorized();

                var permissions = User.FindAll("Permission")
                    .Select(c => c.Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                return Ok(await _alertFeedService.GetAdminFeedAsync(organizationId, permissions, take, await _scope.GetBranchScopeAsync(User), cancellationToken));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
