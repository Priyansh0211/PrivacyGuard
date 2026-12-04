using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ComplianceJobsController : ControllerBase
    {
        private readonly IComplianceJobService _jobService;

        public ComplianceJobsController(IComplianceJobService jobService)
        {
            _jobService = jobService;
        }

        private bool TryGetContext(out Guid organizationId, out Guid? userId)
        {
            organizationId = Guid.Empty;
            userId = null;

            var orgRaw = User.FindFirst("OrganizationId")?.Value;
            if (!Guid.TryParse(orgRaw, out organizationId))
                return false;

            var userRaw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (Guid.TryParse(userRaw, out var parsedUser))
                userId = parsedUser;

            return true;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] ComplianceJobStatus? status, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var jobs = await _jobService.GetByOrganizationAsync(orgId, status, ct);
            return Ok(jobs);
        }

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var job = await _jobService.GetByIdAsync(id, orgId, ct);
            return job == null ? NotFound() : Ok(job);
        }

        [HttpPost("dry-run")]
        public async Task<IActionResult> CreateAndDryRun([FromBody] CreateComplianceJobRequest request, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var job = await _jobService.CreateAndDryRunAsync(orgId, request, ct);
                return Ok(job);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("{id:guid}/approve")]
        public async Task<IActionResult> ApproveAndQueue(Guid id, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out var userId) || !userId.HasValue)
                return BadRequest(new { message = "Valid UserId and OrganizationId claims are required." });

            try
            {
                var job = await _jobService.ApproveAndQueueAsync(id, orgId, userId.Value, ct);
                return job == null ? NotFound() : Ok(job);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("{id:guid}/cancel")]
        public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var job = await _jobService.CancelAsync(id, orgId, ct);
                return job == null ? NotFound() : Ok(job);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        // Manual trigger endpoint for Swagger testing alongside background worker
        [HttpPost("run-due")]
        public async Task<IActionResult> RunDueJobs([FromQuery] int batchSize = 10, CancellationToken ct = default)
        {
            if (!TryGetContext(out _, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var processed = await _jobService.ProcessDueJobsAsync($"swagger-manual-{Environment.MachineName}", batchSize, ct);
            return Ok(new { processedCount = processed });
        }
    }
}