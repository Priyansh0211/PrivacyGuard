using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/vendors")]
    [Authorize]
    public class VendorsController : ControllerBase
    {
        private readonly IVendorGovernanceService _vendorService;

        public VendorsController(IVendorGovernanceService vendorService)
        {
            _vendorService = vendorService;
        }

        private bool TryGetContext(out Guid orgId, out Guid userId)
        {
            orgId = Guid.Empty;
            userId = Guid.Empty;
            return Guid.TryParse(User.FindFirstValue("OrganizationId"), out orgId) && orgId != Guid.Empty &&
                   Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId != Guid.Empty;
        }

        [HttpGet]
        [HasPermission("Vendor.View")]
        public async Task<IActionResult> GetVendors(
            [FromQuery] string? search,
            [FromQuery] string? lifecycleStatus,
            [FromQuery] string? riskLevel,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _)) return Unauthorized();
                var (items, totalCount) = await _vendorService.GetVendorsAsync(orgId, search, lifecycleStatus, riskLevel, page, pageSize, ct);
                return Ok(new { totalCount, page, pageSize, items });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{vendorId:guid}")]
        [HasPermission("Vendor.View")]
        public async Task<IActionResult> GetVendorById(Guid vendorId, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _)) return Unauthorized();
                var vendor = await _vendorService.GetVendorByIdAsync(orgId, vendorId, ct);
                return vendor == null ? NotFound(new { message = "Vendor not found." }) : Ok(vendor);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> CreateVendorRequest([FromBody] CreateVendorRequestDto dto, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
            try
            {
                var created = await _vendorService.CreateVendorRequestAsync(orgId, userId, dto, ct);
                return CreatedAtAction(nameof(GetVendorById), new { vendorId = created.DataProcessorId }, created);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("{vendorId:guid}")]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> UpdateVendorRegistry(Guid vendorId, [FromBody] UpdateVendorRegistryDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _)) return Unauthorized();
                var updated = await _vendorService.UpdateVendorRegistryAsync(orgId, vendorId, dto, ct);
                return updated == null ? NotFound(new { message = "Vendor not found." }) : Ok(updated);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/lifecycle")]
        [HasPermission("Vendor.Approve")]
        public async Task<IActionResult> TransitionLifecycle(Guid vendorId, [FromBody] TransitionVendorLifecycleDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, vendor) = await _vendorService.TransitionLifecycleAsync(orgId, vendorId, userId, dto, ct);
                return success ? Ok(new { message, vendor }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/risk-assessments")]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> SubmitRiskAssessment(Guid vendorId, [FromBody] SubmitVendorRiskAssessmentDto dto, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
            try
            {
                var assessment = await _vendorService.SubmitRiskAssessmentAsync(orgId, vendorId, userId, dto, ct);
                return Ok(assessment);
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/risk-assessments/{assessmentId:guid}/review")]
        [HasPermission("Vendor.Approve")]
        public async Task<IActionResult> ReviewRiskAssessment(
            Guid vendorId, Guid assessmentId, [FromBody] ReviewRiskAssessmentDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, assessment) = await _vendorService.ReviewRiskAssessmentAsync(orgId, vendorId, assessmentId, userId, dto, ct);
                return success ? Ok(new { message, assessment }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/sub-processors")]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> AddSubProcessor(Guid vendorId, [FromBody] CreateSubProcessorDto dto, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _)) return Unauthorized();
            try
            {
                var sub = await _vendorService.AddSubProcessorAsync(orgId, vendorId, dto, ct);
                return Ok(sub);
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/sub-processors/{subProcessorId:guid}/review")]
        [HasPermission("Vendor.Approve")]
        public async Task<IActionResult> ReviewSubProcessor(
            Guid vendorId, Guid subProcessorId, [FromBody] ReviewSubProcessorDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, sub) = await _vendorService.ReviewSubProcessorAsync(orgId, vendorId, subProcessorId, userId, dto, ct);
                return success ? Ok(new { message, subProcessor = sub }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/contracts")]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> AddContract(Guid vendorId, [FromBody] CreateVendorContractDto dto, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _)) return Unauthorized();
            try
            {
                var contract = await _vendorService.AddContractAsync(orgId, vendorId, dto, ct);
                return Ok(contract);
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/reviews")]
        [HasPermission("Vendor.Manage")]
        public async Task<IActionResult> ScheduleReview(Guid vendorId, [FromBody] ScheduleVendorReviewDto dto, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out _)) return Unauthorized();
            try
            {
                var review = await _vendorService.ScheduleReviewAsync(orgId, vendorId, dto, ct);
                return Ok(review);
            }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/reviews/{reviewId:guid}/complete")]
        [HasPermission("Vendor.Approve")]
        public async Task<IActionResult> CompleteReview(
            Guid vendorId, Guid reviewId, [FromBody] CompleteVendorReviewDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, review) = await _vendorService.CompleteReviewAsync(orgId, vendorId, reviewId, userId, dto, ct);
                return success ? Ok(new { message, review }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/offboarding")]
        [HasPermission("Vendor.Offboard")]
        public async Task<IActionResult> InitiateOffboarding(Guid vendorId, [FromBody] InitiateVendorOffboardingDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, offboarding) = await _vendorService.InitiateOffboardingAsync(orgId, vendorId, userId, dto, ct);
                return success ? Ok(new { message, offboarding }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/offboarding/{offboardingId:guid}/complete")]
        [HasPermission("Vendor.Offboard")]
        public async Task<IActionResult> CompleteOffboarding(
            Guid vendorId, Guid offboardingId, [FromBody] CompleteVendorOffboardingDto dto, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();
                var (success, message, offboarding) = await _vendorService.CompleteOffboardingAsync(orgId, vendorId, offboardingId, userId, dto, ct);
                return success ? Ok(new { message, offboarding }) : BadRequest(new { message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{vendorId:guid}/offboarding/{offboardingId:guid}/complete-with-file")]
        [HasPermission("Vendor.Offboard")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> CompleteOffboardingWithFile(
            Guid vendorId,
            Guid offboardingId,
            [FromForm] bool apiKeysAndWebhooksRevoked,
            [FromForm] bool systemAccessClosed,
            [FromForm] string? closureNotes,
            IFormFile? certificateFile,
            CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out var userId)) return Unauthorized();

            await using var stream = certificateFile?.OpenReadStream();
            var (success, message, offboarding) = await _vendorService.CompleteOffboardingWithFileAsync(
                orgId, vendorId, offboardingId, userId,
                apiKeysAndWebhooksRevoked, systemAccessClosed,
                stream, certificateFile?.FileName, closureNotes, ct);

            return success ? Ok(new { message, offboarding }) : BadRequest(new { message });
        }
    }
}