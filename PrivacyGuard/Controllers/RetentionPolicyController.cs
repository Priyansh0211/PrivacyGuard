using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System;
using System.Threading.Tasks;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class RetentionPolicyController : ControllerBase
    {
        private readonly IRetentionPolicyService _retentionPolicyService;
        private readonly IRetentionSweepService _retentionSweepService;

        public RetentionPolicyController(IRetentionPolicyService retentionPolicyService, IRetentionSweepService retentionSweepService)
        {
            _retentionPolicyService = retentionPolicyService;
            _retentionSweepService = retentionSweepService;
        }

        private Guid GetOrganizationId()
        {
            var orgIdString = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(orgIdString, out var orgId) ? orgId : Guid.Empty;
        }

        [HttpGet]
        [HasPermission("RetentionPolicy.View")]
        public async Task<IActionResult> GetAllPolicies()
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var policies = await _retentionPolicyService.GetAllPoliciesAsync(orgId);
            return Ok(policies);
        }

        [HttpGet("{id}")]
        [HasPermission("RetentionPolicy.View")]
        public async Task<IActionResult> GetPolicyById(Guid id)
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var policy = await _retentionPolicyService.GetPolicyByIdAsync(id, orgId);
            if (policy == null) return NotFound(new { Message = $"Policy with ID {id} not found." });

            return Ok(policy);
        }

        [HttpPost]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> CreatePolicy([FromBody] CreateRetentionPolicyDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            try
            {
                var createdPolicy = await _retentionPolicyService.CreatePolicyAsync(dto, orgId);
                return CreatedAtAction(nameof(GetPolicyById), new { id = createdPolicy.PolicyId }, createdPolicy);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { Message = ex.Message });
            }
        }

        [HttpPut("{id}")]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> UpdatePolicy(Guid id, [FromBody] UpdateRetentionPolicyDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            try
            {
                var updatedPolicy = await _retentionPolicyService.UpdatePolicyAsync(id, dto, orgId);
                if (updatedPolicy == null) return NotFound(new { Message = "Policy not found or you don't have access." });

                return Ok(updatedPolicy);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { Message = ex.Message });
            }
        }

        [HttpDelete("{id}")]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> DeletePolicy(Guid id)
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var success = await _retentionPolicyService.DeletePolicyAsync(id, orgId);
            if (!success) return NotFound(new { Message = "Policy not found." });

            return NoContent();
        }

        [HttpGet("metrics")]
        [HasPermission("RetentionPolicy.View")]
        public async Task<IActionResult> GetMetrics()
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var metrics = await _retentionPolicyService.GetDashboardMetricsAsync(orgId);
            return Ok(metrics);
        }

        [HttpGet("queue")]
        [HasPermission("RetentionPolicy.View")]
        public async Task<IActionResult> GetErasureQueue()
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var queueList = await _retentionPolicyService.GetErasureQueueAsync(orgId);
            return Ok(queueList);
        }

        [HttpGet("erased")]
        [HasPermission("RetentionPolicy.View")]
        public async Task<IActionResult> GetErasedRecords()
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var erasedRecords = await _retentionPolicyService.GetErasedRecordsAsync(orgId);
            return Ok(erasedRecords);
        }

        [HttpPatch("legal-hold/{dataPrincipalId}")]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> SetLegalHold(Guid dataPrincipalId, [FromBody] LegalHoldRequestDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var updated = await _retentionPolicyService.SetLegalHoldAsync(dataPrincipalId, orgId, dto);
            if (!updated) return NotFound(new { Message = "DataPrincipal not found in your organization." });

            return Ok(new
            {
                Message = dto.IsOnLegalHold ? "Legal hold applied." : "Legal hold removed.",
                DataPrincipalId = dataPrincipalId,
                IsOnLegalHold = dto.IsOnLegalHold,
                Reason = dto.IsOnLegalHold ? dto.Reason?.Trim() : null
            });
        }

        [HttpPost("run")]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> RunRetentionJobNow()
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            var processedCount = await _retentionPolicyService.ExecuteErasureJobForOrganizationAsync(orgId);
            var sweep = await _retentionSweepService.QueueExternalSweepsAsync(orgId);
            return Ok(new
            {
                Message = "Retention and erasure job executed.",
                ProcessedRecords = processedCount,
                ExternalSweep = sweep,
                ExecutedAtUtc = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Step 10: create RetentionSweep jobs for people already anonymized in Kavach who are still linked to
        /// an external source (also catches the backlog from before Step 10). Jobs wait for DPO approval
        /// unless RetentionSweep:AutoApprove is on.
        /// </summary>
        [HttpPost("external-sweep")]
        [HasPermission("RetentionPolicy.Manage")]
        public async Task<IActionResult> QueueExternalSweeps(CancellationToken ct)
        {
            var orgId = GetOrganizationId();
            if (orgId == Guid.Empty) return Unauthorized("Organization context missing.");

            return Ok(await _retentionSweepService.QueueExternalSweepsAsync(orgId, ct));
        }
    }
}