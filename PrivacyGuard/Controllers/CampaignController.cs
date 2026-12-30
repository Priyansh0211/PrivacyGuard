using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Filters;
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class CampaignController : ControllerBase
    {
        private readonly ICampaignService _campaignService;
        public CampaignController(ICampaignService campaignService) { _campaignService = campaignService; }

        private bool IsInternalUser() => (User.FindFirstValue(ClaimTypes.Role) ?? "") != "DataPrincipal";

        [HttpPost("create")]
        [HasPermission("Campaigns.Create")]
        public async Task<IActionResult> CreateCampaign([FromBody] CreateCampaignDto dto)
        {
            try
            {
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(orgIdStr)) return Unauthorized();
                var campaign = await _campaignService.CreateCampaignAsync(dto, Guid.Parse(orgIdStr));
                return Ok(new { message = "Campaign created successfully.", campaignId = campaign.CampaignId });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("my-pending")]
        public async Task<IActionResult> GetMyPendingCampaigns()
        {
            try
            {
                var actorIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");
                var userRole = User.FindFirstValue(ClaimTypes.Role) ?? "NormalUser";
                if (string.IsNullOrEmpty(actorIdStr) || string.IsNullOrEmpty(orgIdStr)) return Unauthorized();

                var campaigns = await _campaignService.GetMyActiveCampaignsAsync(Guid.Parse(orgIdStr), Guid.Parse(actorIdStr), userRole, IsInternalUser());
                        return Ok(campaigns);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("respond")]
        public async Task<IActionResult> SubmitResponse([FromBody] SubmitCampaignResponseDto dto)
        {
            try
            {
                var actorIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(actorIdStr) || string.IsNullOrEmpty(orgIdStr)) return Unauthorized();

                var response = await _campaignService.SubmitCampaignResponseAsync(dto, Guid.Parse(actorIdStr), Guid.Parse(orgIdStr), IsInternalUser());
                return Ok(new { message = "Response recorded successfully.", responseStatus = response.ResponseStatus });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("audiences")]
        [HasPermission("Campaigns.Create")]
        public async Task<IActionResult> GetAudienceList([FromQuery] string type = "customer")
        {
            try
            {
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(orgIdStr)) return Unauthorized();
                var audiences = await _campaignService.GetAudienceListAsync(Guid.Parse(orgIdStr), type);
                return Ok(audiences);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("link-audience")]
        [HasPermission("Campaigns.Create")]
        public async Task<IActionResult> LinkAudience([FromBody] LinkAudienceRequestDto request)
        {
            try
            {
                var success = await _campaignService.AssignAudienceAsync(request);
                if (!success) return BadRequest(new { message = "No valid Audience selected." });
                return Ok(new { message = "Audience successfully linked to the campaign!" });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("all")]
        [HasPermission("Campaigns.View")]
        public async Task<IActionResult> GetAllCampaigns()
        {
            try
            {
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(orgIdStr)) return Unauthorized();
                return Ok(await _campaignService.GetAllCampaignsAsync(Guid.Parse(orgIdStr)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id}/stats")]
        [HasPermission("Campaigns.View")]
        public async Task<IActionResult> GetCampaignStats(Guid id)
        {
            try
            {
                var orgIdStr = User.FindFirstValue("OrganizationId");
                if (string.IsNullOrEmpty(orgIdStr)) return Unauthorized();
                var stats = await _campaignService.GetCampaignStatsAsync(id, Guid.Parse(orgIdStr));
                return Ok(stats);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}