using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Filters; // 🚨 Naya Custom Filter Import Kiya
using System.Security.Claims;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize] // Requires login (Token validation)
    public class DpiaController : ControllerBase
    {
        private readonly IDpiaService _dpiaService;

        public DpiaController(IDpiaService dpiaService)
        {
            _dpiaService = dpiaService;
        }

        // Helper method to extract OrgId
        private Guid GetOrganizationId()
        {
            var orgIdStr = User.FindFirstValue("OrganizationId");
            return string.IsNullOrEmpty(orgIdStr) ? Guid.Empty : Guid.Parse(orgIdStr);
        }

        // Helper method to extract UserId
        private string GetUserId()
        {
            return User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        }

        [HttpGet("all")]
        [HasPermission("DPIA.View")]
        public async Task<IActionResult> GetAllDpia()
        {
            try
            {
                var orgId = GetOrganizationId();
                if (orgId == Guid.Empty) return Unauthorized("Invalid Organization.");

                var records = await _dpiaService.GetAllDpiaAsync(orgId);
                return Ok(records);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id}")]
        [HasPermission("DPIA.View")]
        public async Task<IActionResult> GetDpiaDetails(Guid id)
        {
            try
            {
                var orgId = GetOrganizationId();
                if (orgId == Guid.Empty) return Unauthorized("Invalid Organization.");

                var record = await _dpiaService.GetDpiaByIdAsync(id, orgId);
                if (record == null) return NotFound("Record not found or unauthorized access.");

                return Ok(record);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("create")]
        [HasPermission("DPIA.Create")]
        public async Task<IActionResult> CreateDpia([FromBody] CreateDpiaDto dto)
        {
            try
            {
                var orgId = GetOrganizationId();
                var userId = GetUserId();

                if (orgId == Guid.Empty || string.IsNullOrEmpty(userId))
                    return Unauthorized("Invalid security token.");

                var record = await _dpiaService.CreateDpiaAsync(dto, userId, orgId);
                return Ok(new { message = "DPIA Record created successfully.", data = record });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("{id}/review")]
        [HasPermission("DPIA.Approve")]
        public async Task<IActionResult> ReviewDpia(Guid id, [FromBody] ReviewDpiaDto dto)
        {
            try
            {
                var orgId = GetOrganizationId();
                var reviewerId = GetUserId(); // DPO ka UserId

                if (orgId == Guid.Empty || string.IsNullOrEmpty(reviewerId))
                    return Unauthorized("Invalid security token.");

                var result = await _dpiaService.ReviewDpiaAsync(id, orgId, dto, reviewerId);

                if(!result.IsSuccess)
                    return BadRequest(new { message = result.ErrorMessage });

                return Ok(new {success = true , message = $"DPIA {dto.Action} processed successfully." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}