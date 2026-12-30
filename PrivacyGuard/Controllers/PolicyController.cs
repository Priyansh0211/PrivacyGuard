using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System.Security.Claims;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PolicyController : ControllerBase
    {
        private readonly IPolicyDecisionService _policyService;
        private readonly ApplicationDbContext _db;

        public PolicyController(IPolicyDecisionService policyService, ApplicationDbContext db)
        {
            _policyService = policyService;
            _db = db;
        }

        private bool TryGetOrganizationId(out Guid orgId)
        {
            orgId = Guid.Empty;
            var raw = User.FindFirstValue("OrganizationId");
            return Guid.TryParse(raw, out orgId) && orgId != Guid.Empty;
        }

        /// <summary>
        /// #2 Consent validation before processing.
        /// Evaluates purpose rules + consent validity and logs tamper-evident audit evidence.
        /// </summary>
        [HttpPost("evaluate")]
        public async Task<IActionResult> Evaluate([FromBody] PolicyDecisionRequestDto request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Unauthorized(new { message = "OrganizationId missing in token." });

                var decision = await _policyService.EvaluateAsync(orgId, request, ct);
                return Ok(decision);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// #7 Audit Evidence lookup for policy evaluations (for DPO / Compliance Audit).
        /// </summary>
        [HttpGet("evaluations")]
        [HasPermission("Audit.View")]
        public async Task<IActionResult> GetEvaluationLogs(
            [FromQuery] Guid? dataPrincipalId,
            [FromQuery] Guid? purposeId,
            [FromQuery] string? decision,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 25,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Unauthorized(new { message = "OrganizationId missing in token." });

                page = Math.Max(1, page);
                pageSize = Math.Clamp(pageSize, 1, 100);

                var query = _db.PolicyEvaluationLogs
                    .AsNoTracking()
                    .Where(e => e.OrganizationId == orgId);

                if (dataPrincipalId.HasValue)
                    query = query.Where(e => e.DataPrincipalId == dataPrincipalId.Value);

                if (purposeId.HasValue)
                    query = query.Where(e => e.ConsentPurposeId == purposeId.Value);

                if (!string.IsNullOrWhiteSpace(decision))
                    query = query.Where(e => e.Decision == decision.Trim().ToUpperInvariant());

                var total = await query.CountAsync(ct);
                var items = await query
                    .OrderByDescending(e => e.EvaluatedAtUtc)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(ct);

                return Ok(new { totalCount = total, page, pageSize, items });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}