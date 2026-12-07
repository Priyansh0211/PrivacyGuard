using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;
using System;
using System.Security.Claims;
using System.Threading.Tasks;

namespace PrivacyGuard.Controllers
{
    [Route("api/v1/[controller]")]
    [ApiController]
    [Authorize]
    public class RulesAndActsController : ControllerBase
    {
        private readonly IRuleAndActService _service;

        public RulesAndActsController(IRuleAndActService service)
        {
            _service = service;
        }

        private bool TryGetTokenOrgId(out Guid tokenOrgId)
        {
            var orgIdClaim = User.FindFirstValue("OrganizationId");
            return Guid.TryParse(orgIdClaim, out tokenOrgId) && tokenOrgId != Guid.Empty;
        }

        [HttpGet("organization/{orgId:guid}")]
        public async Task<IActionResult> GetRules(Guid orgId)
        {
            if (!TryGetTokenOrgId(out var tokenOrgId))
                return Unauthorized(new { success = false, message = "Organization ID missing in token." });

            if (orgId != tokenOrgId)
                return Forbid();

            var rules = await _service.GetRulesAsync(tokenOrgId);
            return Ok(new { success = true, data = rules });
        }

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> GetRuleById(Guid id)
        {
            if (!TryGetTokenOrgId(out var tokenOrgId))
                return Unauthorized(new { success = false, message = "Organization ID missing in token." });

            var rule = await _service.GetRuleByIdAsync(id);
            if (rule == null)
                return NotFound(new { success = false, message = "Rule not found" });

            if (rule.OrganizationId != tokenOrgId)
                return Forbid();

            return Ok(new { success = true, data = rule });
        }

        [HttpPost]
        [HasPermission("Rules.Manage")]
        public async Task<IActionResult> CreateRule([FromBody] CreateRuleDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            if (!TryGetTokenOrgId(out var tokenOrgId))
                return Unauthorized(new { success = false, message = "Organization ID missing in token." });

            // Cross-tenant injection rokne ke liye token ka OrganizationId enforce karo
            if (dto.OrganizationId != Guid.Empty && dto.OrganizationId != tokenOrgId)
                return Forbid();

            dto.OrganizationId = tokenOrgId;

            var createdRule = await _service.CreateRuleAsync(dto);
            return CreatedAtAction(nameof(GetRuleById), new { id = createdRule.Id }, new { success = true, data = createdRule });
        }

        [HttpDelete("{id:guid}")]
        [HasPermission("Rules.Manage")]
        public async Task<IActionResult> DeleteRule(Guid id)
        {
            if (!TryGetTokenOrgId(out var tokenOrgId))
                return Unauthorized(new { success = false, message = "Organization ID missing in token." });

            var existingRule = await _service.GetRuleByIdAsync(id);
            if (existingRule == null)
                return NotFound(new { success = false, message = "Rule not found" });

            if (existingRule.OrganizationId != tokenOrgId)
                return Forbid();

            var deleted = await _service.DeleteRuleAsync(id);
            if (!deleted)
                return NotFound(new { success = false, message = "Rule not found" });

            return Ok(new { success = true, message = "Rule deleted successfully" });
        }
    }
}