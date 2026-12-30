using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class GrievanceController : ControllerBase
    {
        private readonly IGrievanceService _grievanceService;
        private readonly IBreachService _breachService;
        private readonly IAccessScopeService _scope;

        public GrievanceController(IGrievanceService grievanceService, IBreachService breachService, IAccessScopeService scope)
        {
            _grievanceService = grievanceService;
            _breachService = breachService;
            _scope = scope;
        }

        // Staff in a branch work only on grievances of people in their branch. A data principal is checked
        // by ownership in the service instead.
        private async Task<bool> StaffMaySeeAsync(Guid orgId, Guid grievanceId) =>
            User.FindFirstValue("UserType") == "DataPrincipal"
            || await _scope.CanSeeAsync(orgId, await _scope.GetBranchScopeAsync(User), ScopedRecordKind.Grievance, grievanceId);

        private (bool isValid, Guid userId, Guid orgId) GetUserClaims()
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var orgIdStr = User.FindFirstValue("OrganizationId");

            if (Guid.TryParse(userIdStr, out Guid userId) && Guid.TryParse(orgIdStr, out Guid orgId))
            {
                return (true, userId, orgId);
            }
            return (false, Guid.Empty, Guid.Empty);
        }

        private bool IsAdminUser() => User.HasClaim(c => c.Type == "Permission" && c.Value == "Grievances.Manage");

        // 1. Get Details
        [HttpGet("{id}")]
        public async Task<IActionResult> GetGrievanceDetails(Guid id)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                var userType = User.FindFirstValue("UserType");
                if (userType is not ("InternalUser" or "DataPrincipal")) return Unauthorized();

                bool isAdmin = userType == "InternalUser" && IsAdminUser();
                if (!await StaffMaySeeAsync(claims.orgId, id)) return NotFound(new { message = "Grievance not found." });

                var result = await _grievanceService.GetGrievanceDetailsAsync(id, claims.userId ,claims.orgId, IsAdminUser());
                if (result == null) return NotFound(new { message = "Grievance not found." });

                return Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 2. Raise Ticket (For Data Principal)
        [HttpPost("raise")]
        public async Task<IActionResult> RaiseGrievance([FromBody] CreateGrievanceDto dto)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                var userType = User.FindFirstValue("UserType");

                if(userType != "DataPrincipal")
                {
                    return Forbid();
                }

                var ticketId = await _grievanceService.CreateGrievanceAsync(claims.userId, claims.orgId, dto);
                return Ok(new { message = "Grievance submitted successfully.", ticketId = ticketId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 3. Get ALL (For DPO/Admin)
        [HttpGet("all")]
        [HasPermission("Grievances.View")]
        public async Task<IActionResult> GetAllGrievances(
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] string? status,
            [FromQuery] string? severity)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();
                var scope = await _scope.GetBranchScopeAsync(User);

                // With ?page= one page comes back: { items, totalCount, page, pageSize, totalPages }.
                if (page.HasValue)
                    return Ok(await _grievanceService.GetGrievancesPageAsync(claims.orgId, search, status, severity, page, pageSize, scope));

                var grievances = await _grievanceService.GetAllGrievancesAsync(claims.orgId, scope);
                return Ok(grievances);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Totals for the tiles and the dashboard: { total, open, inProgress, resolved, escalated, byStatus }.
        [HttpGet("stats")]
        [HasPermission("Grievances.View")]
        public async Task<IActionResult> GetGrievanceStats()
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                return Ok(await _grievanceService.GetStatsAsync(claims.orgId, await _scope.GetBranchScopeAsync(User)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 🚨 4. Get MY Tickets (For Data Principal)
        [HttpGet("my-grievances")]
        public async Task<IActionResult> GetMyGrievances()
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                var grievances = await _grievanceService.GetMyGrievancesAsync(claims.userId, claims.orgId);
                return Ok(grievances);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 5. Assign to Me (For DPO)
        [HttpPatch("{id}/assign")]
        [HasPermission("Grievances.Manage")]
        public async Task<IActionResult> AssignToMe(Guid id)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                if (!await StaffMaySeeAsync(claims.orgId, id)) return NotFound(new { message = "Grievance not found." });
                var success = await _grievanceService.AssignTicketAsync(id, claims.orgId, claims.userId);
                if (!success) return NotFound(new { message = "Grievance not found." });
                return Ok(new { message = "Ticket assigned successfully and is now In Progress." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 🚨 6. Resolve Ticket (For DPO)
        [HttpPatch("{id}/resolve")]
        [HasPermission("Grievances.Manage")]
        public async Task<IActionResult> ResolveGrievance(Guid id)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                if (!await StaffMaySeeAsync(claims.orgId, id)) return NotFound(new { message = "Grievance not found." });
                try
                {
                    var success = await _grievanceService.ResolveGrievanceAsync(id, claims.orgId, claims.userId);
                    if (!success) return NotFound(new { message = "Grievance not found." });
                    return Ok(new { message = "Grievance has been marked as Resolved." });
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 7. Add Reply/Internal Note
        [HttpPost("{id}/reply")]
        public async Task<IActionResult> AddReply(Guid id, [FromBody] AddGrievanceMessageDto dto)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                var userType = User.FindFirstValue("UserType");
                if (userType is not ("InternalUser" or "DataPrincipal")) return Unauthorized();

                bool isAdmin = userType == "InternalUser" && IsAdminUser();
                var isDataPrincipal = userType == "DataPrincipal";
                if (!await StaffMaySeeAsync(claims.orgId, id)) return NotFound(new { message = "Grievance not found." });
                var success = await _grievanceService.AddReplyAsync(id, claims.userId, isDataPrincipal, claims.orgId, dto, isAdmin);

                if (!success) return NotFound(new { message = "Grievance not found." });
                return Ok(new { message = dto.IsInternal && isAdmin ? "Internal note added." : "Reply sent successfully." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 8. Escalate to Breach
        [HttpPost("{id}/escalate-to-breach")]
        [HasPermission("Breaches.Manage")] // Strict check
        public async Task<IActionResult> EscalateToBreach(Guid id, [FromBody] EscalateToBreachDto dto)
        {
            try
            {
                var claims = GetUserClaims();
                if (!claims.isValid) return Unauthorized();

                if (!await StaffMaySeeAsync(claims.orgId, id)) return BadRequest(new { message = "Error: Grievance not found." });
                var result = await _breachService.EscalateGrievanceToBreachAsync(id, claims.userId, claims.orgId, dto);

                if (result.StartsWith("Error")) return BadRequest(new { message = result });

                return Ok(new { message = "Grievance successfully escalated to a Data Breach Incident." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}