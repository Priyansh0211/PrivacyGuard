using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.Security.Claims;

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
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> GetAll([FromQuery] ComplianceJobStatus? status, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var jobs = await _jobService.GetByOrganizationAsync(orgId, status, ct);
            return Ok(jobs);
        }

        [HttpGet("{id:guid}")]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var job = await _jobService.GetByIdAsync(id, orgId, ct);
            return job == null ? NotFound() : Ok(job);
        }

        [HttpPost("dry-run")]
        [HasPermission("ComplianceJob.Run")]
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
        [HasPermission("ComplianceJob.Approve")]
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
        [HasPermission("ComplianceJob.Run")]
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

        [HttpPost("{id:guid}/retry")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var job = await _jobService.RetryAsync(id, orgId, ct);
                return job == null ? NotFound() : Ok(job);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        // Manual trigger endpoint for Swagger testing alongside background worker
        [HttpPost("run-due")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> RunDueJobs([FromQuery] int batchSize = 10, CancellationToken ct = default)
        {
            if (!TryGetContext(out var orgId, out _))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            batchSize = Math.Clamp(batchSize, 1, 50);

            // Sirf caller ki organization ke jobs
            var processed = await _jobService.ProcessDueJobsAsync($"m-{Guid.NewGuid():N}", batchSize, ct, organizationId: orgId);
            return Ok(new { processedCount = processed });
        }
    }
}