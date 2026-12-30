using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class NoticeController : ControllerBase
    {
        private readonly INoticeService _noticeService;

        public NoticeController(INoticeService noticeService)
        {
            _noticeService = noticeService;
        }

        private (bool isValid, Guid orgId) GetOrgIdClaim()
        {
            var orgIdStr = User.FindFirstValue("OrganizationId");
            if (Guid.TryParse(orgIdStr, out Guid orgId)) return (true, orgId);
            return (false, Guid.Empty);
        }

        [HttpGet("all")]
        [HasPermission("Notices.View")]
        public async Task<IActionResult> GetAllNotices()
        {
            try
            {
                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                var result = await _noticeService.GetAllNoticesAsync(claim.orgId);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("create")]
        [HasPermission("Notices.Create")]
        public async Task<IActionResult> CreateNotice([FromBody] CreateNoticeDto dto)
        {
            try
            {
                if (!ModelState.IsValid) return BadRequest(ModelState);

                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                var noticeId = await _noticeService.CreateNoticeAsync(dto, claim.orgId);
                return Ok(new { message = "Notice created successfully.", noticeId = noticeId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id}")]
        [HasPermission("Notices.View")]
        public async Task<IActionResult> GetNoticeDetails(Guid id)
        {
            try
            {
                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                var notice = await _noticeService.GetNoticeDetailsAsync(id, claim.orgId);
                if (notice == null) return NotFound(new { message = "Notice not found." });

                return Ok(notice);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("{id}")]
        [HasPermission("Notices.Update")]
        public async Task<IActionResult> UpdateNotice(Guid id, [FromBody] UpdateNoticeDto dto)
        {
            try
            {
                if(!ModelState.IsValid) return BadRequest(ModelState);

                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                try
                {
                    var success = await _noticeService.UpdateNoticeAsync(id, dto, claim.orgId);
                    if (!success) return NotFound(new { message = "Notice not found or you don't have access." });

                    return Ok(new { message = "Notice updated successfully with Template and Purposes." });
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new { message = ex.Message });
                }
                catch (KeyNotFoundException ex)
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("{id}/publish")]
        [HasPermission("Notices.Publish")]
        public async Task<IActionResult> PublishNotice(Guid id)
        {
            try
            {
                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                try
                {
                    var success = await _noticeService.PublishNoticeAsync(id, claim.orgId);
                    if (!success) return BadRequest(new { message = "Notice not found or already published." });

                    return Ok(new { message = "Notice published successfully and securely hashed." });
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

        [HttpPost("{id}/create-version")]
        [HasPermission("Notices.Create")]
        public async Task<IActionResult> CreateNewVersion(Guid id)
        {
            try
            {
                var claim = GetOrgIdClaim();
                if (!claim.isValid) return Unauthorized(new { message = "Invalid Organization Token" });

                var newNoticeId = await _noticeService.CreateNewVersionAsync(id, claim.orgId);

                if (newNoticeId == null)
                    return BadRequest(new { message = "Notice not found or it is not in 'Published' state yet." });

                return Ok(new
                {
                    message = "New version created successfully. It is currently in Draft mode.",
                    noticeId = newNoticeId
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}