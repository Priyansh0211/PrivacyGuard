using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class AuditController : ControllerBase
    {
        private readonly IAuditService _auditService;
        private readonly IAccessScopeService _scope;

        public AuditController(IAuditService auditService, IAccessScopeService scope)
        {
            _auditService = auditService;
            _scope = scope;
        }

        [HttpGet("logs")]
        [HasPermission("Audit.View")]
        public async Task<IActionResult> GetAuditLogs(
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] string? action,
            [FromQuery] string? table,
            [FromQuery] string? outcome,
            [FromQuery] DateTime? from,
            [FromQuery] DateTime? to,
            CancellationToken cancellationToken)
        {
            try
            {
                var orgIdClaim = User.FindFirst("OrganizationId")?.Value;

                if (string.IsNullOrEmpty(orgIdClaim) || !Guid.TryParse(orgIdClaim, out Guid organizationId))
                {
                    return Unauthorized(new { Error = "Invalid token or organization data." });
                }
                // With ?page= the answer is one page: { items, totalCount, page, pageSize, totalPages }.
                // Without it the old full list is returned (kept only for older screens; it is slow on a big trail).
                if (page.HasValue)
                {
                    var filter = new AuditLogQuery { Search = search, Action = action, Table = table, Outcome = outcome, From = from, To = to };
                    return Ok(await _auditService.SearchOrganizationLogsAsync(organizationId, filter, page, pageSize, await _scope.GetBranchScopeAsync(User), cancellationToken));
                }

                var logs = await _auditService.GetOrganizationLogsAsync(organizationId, await _scope.GetBranchScopeAsync(User));
                return Ok(logs);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Totals for the summary tiles and the choices for the filter boxes, for the whole trail.
        [HttpGet("logs/summary")]
        [HasPermission("Audit.View")]
        public async Task<IActionResult> GetAuditSummary(CancellationToken cancellationToken)
        {
            try
            {
                var orgIdClaim = User.FindFirst("OrganizationId")?.Value;
                if (string.IsNullOrEmpty(orgIdClaim) || !Guid.TryParse(orgIdClaim, out Guid organizationId))
                    return Unauthorized(new { Error = "Invalid token or organization data." });

                return Ok(await _auditService.GetOrganizationLogSummaryAsync(organizationId, await _scope.GetBranchScopeAsync(User), cancellationToken));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
