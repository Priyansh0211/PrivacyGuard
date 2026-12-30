using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System.Security.Claims;
using PrivacyGuard.Helpers;


namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize] // Is controller ki har API ke liye token chahiye
    public class BreachController : ControllerBase
    {
        private readonly IBreachService _breachService;

        public BreachController(IBreachService breachService)
        {
            _breachService = breachService;
        }

        // 1. Employee Report API
        // Koi bhi logged-in employee breach report kar sakta hai (No specific permission needed)
        [HttpPost("report")]
        public async Task<IActionResult> ReportIncident([FromBody] ReportBreachDto dto)
        {
            try
            {
                var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");

                if (string.IsNullOrEmpty(userIdStr) || string.IsNullOrEmpty(orgIdStr))
                    return Unauthorized(new { message = "Invalid token claims." });

                var userId = Guid.Parse(userIdStr);
                dto.OrganizationId = Guid.Parse(orgIdStr);

                var result = await _breachService.ReportIncidentAsync(userId, dto);
                if (!result.IsSuccess) return BadRequest(new { message = result.ErrorMessage });

                return Ok(new { message = "Security incident reported successfully." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // GET /api/Breach/my-reports: the incidents the signed-in user reported, with their current status.
        // Any signed-in user, own reports only (replaces the copy the browser used to keep).
        [HttpGet("my-reports")]
        public async Task<IActionResult> GetMyReports()
        {
            try
            {
                var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (!Guid.TryParse(userIdStr, out var userId) || !Guid.TryParse(orgIdStr, out var orgId))
                    return Unauthorized(new { message = "Invalid token claims." });

                return Ok(await _breachService.GetMyReportsAsync(orgId, userId));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 2. Admin Dashboard API
        [HttpGet("all")]
        [HasPermission("Breaches.View")] // Dynamic RBAC Applied
        public async Task<IActionResult> GetAllIncidents()
        {
            try
            {
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(orgIdStr)) return Unauthorized();

                var incidents = await _breachService.GetAllIncidentsAsync(Guid.Parse(orgIdStr));
                return Ok(incidents);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 3. Admin Assign API (Smart Trigger)
        [HttpPatch("{id}/assign")]
        [HasPermission("Breaches.Manage")] // Dynamic RBAC Applied
        public async Task<IActionResult> AssignIncident(Guid id)
        {
            try
            {
                var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");

                var result = await _breachService.AssignIncidentAsync(id, Guid.Parse(orgIdStr!), Guid.Parse(adminIdStr!));
                if (!result.IsSuccess) return NotFound(new { message = result.ErrorMessage });

                return Ok(new { message = "Incident assigned to you and status updated to Investigating." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 4. Admin Update/Close API
        [HttpPatch("{id}/update")]
        [HasPermission("Breaches.Manage")] // Dynamic RBAC Applied
        public async Task<IActionResult> UpdateIncident(Guid id, [FromBody] UpdateBreachStatusDto dto)
        {
            try
            {
                var adminIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");

                var result = await _breachService.UpdateIncidentStatusAsync(id, Guid.Parse(orgIdStr!), Guid.Parse(adminIdStr!), dto);
                if (!result.IsSuccess) return BadRequest(new { message = result.ErrorMessage });

                return Ok(new { message = $"Incident status updated to {dto.Status}." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}