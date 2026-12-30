using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Helpers;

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

        private bool TryGetTokenOrganizationId(out Guid tokenOrgId)
        {
            tokenOrgId = Guid.Empty;
            var orgClaim = User.FindFirstValue("OrganizationId");
            return !string.IsNullOrWhiteSpace(orgClaim) && Guid.TryParse(orgClaim, out tokenOrgId);
        }

        // 1. GET: api/v1/RulesAndActs/organization/{orgId}
        [HttpGet("organization/{orgId:guid}")]
        public async Task<IActionResult> GetRules(Guid orgId)
        {
            try
            {
                if (!TryGetTokenOrganizationId(out var tokenOrgId))
                    return Unauthorized(new { success = false, message = "Organization ID missing in token." });

                // SEC-01: Doosri org ka data access karne par 404 return karo
                if (orgId != tokenOrgId)
                    return NotFound(new { success = false, message = "Rules not found." });

                var rules = await _service.GetRulesAsync(tokenOrgId);
                return Ok(new { success = true, data = rules });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 2. GET: api/v1/RulesAndActs/{id}
        [HttpGet("{id:guid}")]
        public async Task<IActionResult> GetRuleById(Guid id)
        {
            try
            {
                if (!TryGetTokenOrganizationId(out var tokenOrgId))
                    return Unauthorized(new { success = false, message = "Organization ID missing in token." });

                var rule = await _service.GetRuleByIdAsync(id);

                if (rule == null || rule.OrganizationId != tokenOrgId)
                    return NotFound(new { success = false, message = "Rule not found" });

                return Ok(new { success = true, data = rule });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 3. POST: api/v1/RulesAndActs
        [HttpPost]
        [HasPermission("Rules.Manage")]
        public async Task<IActionResult> CreateRule([FromBody] CreateRuleDto dto)
        {
            try
            {
                if (!ModelState.IsValid) return BadRequest(ModelState);

                if (!TryGetTokenOrganizationId(out var tokenOrgId))
                    return Unauthorized(new { success = false, message = "Organization ID missing in token." });

                if (dto.OrganizationId != Guid.Empty && dto.OrganizationId != tokenOrgId)
                    return NotFound(new { success = false, message = "Organization not found." });

                dto.OrganizationId = tokenOrgId;

                var createdRule = await _service.CreateRuleAsync(dto);
                return CreatedAtAction(nameof(GetRuleById), new { id = createdRule.Id }, new { success = true, data = createdRule });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // 4. DELETE: api/v1/RulesAndActs/{id}
        [HttpDelete("{id:guid}")]
        [HasPermission("Rules.Manage")]
        public async Task<IActionResult> DeleteRule(Guid id)
        {
            try
            {
                if (!TryGetTokenOrganizationId(out var tokenOrgId))
                    return Unauthorized(new { success = false, message = "Organization ID missing in token." });

                var existingRule = await _service.GetRuleByIdAsync(id);
                if (existingRule == null || existingRule.OrganizationId != tokenOrgId)
                    return NotFound(new { success = false, message = "Rule not found" });

                var deleted = await _service.DeleteRuleAsync(id);
                if (!deleted) return NotFound(new { success = false, message = "Rule not found" });

                return Ok(new { success = true, message = "Rule deleted successfully" });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}