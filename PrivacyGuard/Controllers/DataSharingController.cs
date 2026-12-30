using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/data-sharing")]
    [Authorize]
    public class DataSharingController : ControllerBase
    {
        private readonly IDataSharingService _service;
        private readonly ILogger<DataSharingController> _logger;

        public DataSharingController(
            IDataSharingService service,
            ILogger<DataSharingController> logger)
        {
            _service = service;
            _logger = logger;
        }

        private bool TryGetContext(out Guid organizationId, out Guid userId)
        {
            organizationId = Guid.Empty;
            userId = Guid.Empty;

            var orgClaim = User.FindFirst("OrganizationId")?.Value;
            var userClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            return Guid.TryParse(orgClaim, out organizationId) && organizationId != Guid.Empty &&
                   Guid.TryParse(userClaim, out userId) && userId != Guid.Empty;
        }

        // 1. List Data Sharing Requests
        [HttpGet("requests")]
        [HasPermission("DataSharing.View")]
        public async Task<IActionResult> GetRequests(
            [FromQuery] string? sharingType,
            [FromQuery] string? status,
            [FromQuery] string? search,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            if (!TryGetContext(out var orgId, out _))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (items, totalCount) = await _service.GetRequestsAsync(orgId, sharingType, status, search, page, pageSize, ct);
                return Ok(new { success = true, totalCount, page, pageSize, data = items });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching data sharing requests for Org {OrganizationId}", orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while retrieving data sharing requests." });
            }
        }

        // 2. Get Single Request Details (Policy Result, Approvals & Disclosure Evidence)
        [HttpGet("requests/{id:guid}")]
        [HasPermission("DataSharing.View")]
        public async Task<IActionResult> GetRequestById(Guid id, CancellationToken ct = default)
        {
            if (!TryGetContext(out var orgId, out _))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var detail = await _service.GetRequestByIdAsync(orgId, id, ct);
                if (detail == null)
                    return NotFound(new { success = false, message = "Data sharing request not found." });

                return Ok(new { success = true, data = detail });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching data sharing request {RequestId} for Org {OrganizationId}", id, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while retrieving the request details." });
            }
        }

        // 3. Create Data Sharing Request + Auto Policy Decision Engine Check
        [HttpPost("requests")]
        [HasPermission("DataSharing.Manage")]
        public async Task<IActionResult> CreateRequest([FromBody] CreateDataSharingRequestDto dto, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!TryGetContext(out var orgId, out var userId))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var created = await _service.CreateRequestAsync(orgId, userId, dto, ct);
                return CreatedAtAction(nameof(GetRequestById), new { id = created.DataSharingRequestId }, new
                {
                    success = true,
                    message = "Data sharing request created and validated against Policy Decision Engine.",
                    data = created
                });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { success = false, message = ex.Message });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating data sharing request for Org {OrganizationId}", orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while creating the data sharing request." });
            }
        }

        // 4. Revalidate Purpose & Basis against Policy Decision Engine
        [HttpPost("requests/{id:guid}/validate-policy")]
        [HasPermission("DataSharing.Manage")]
        public async Task<IActionResult> RevalidatePolicy(Guid id, CancellationToken ct = default)
        {
            if (!TryGetContext(out var orgId, out _))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (success, message, request) = await _service.RevalidatePolicyAsync(orgId, id, ct);
                if (!success)
                    return BadRequest(new { success = false, message });

                return Ok(new { success = true, message, data = request });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error revalidating policy for request {RequestId} in Org {OrganizationId}", id, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while validating policy." });
            }
        }

        // 5. Data Minimisation Step (Lock exact subset of fields to share)
        [HttpPost("requests/{id:guid}/minimize")]
        [HasPermission("DataSharing.Manage")]
        public async Task<IActionResult> MinimizeFields(Guid id, [FromBody] MinimizeDataSharingDto dto, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!TryGetContext(out var orgId, out var userId))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (success, message, request) = await _service.MinimizeFieldsAsync(orgId, id, userId, dto, ct);
                if (!success)
                    return BadRequest(new { success = false, message });

                return Ok(new { success = true, message, data = request });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error minimizing fields for request {RequestId} in Org {OrganizationId}", id, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred during data minimisation." });
            }
        }

        // 6. Multi-Stage Approval Workflow (DataOwner -> PrivacyLegal -> AuthorizedApprover)
        [HttpPost("requests/{id:guid}/review")]
        [HasPermission("DataSharing.Approve")]
        public async Task<IActionResult> ReviewRequest(Guid id, [FromBody] ReviewDataSharingDto dto, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!TryGetContext(out var orgId, out var userId))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (success, message, request) = await _service.ReviewRequestAsync(orgId, id, userId, dto, ct);
                if (!success)
                    return BadRequest(new { success = false, message });

                return Ok(new { success = true, message, data = request });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reviewing request {RequestId} in Org {OrganizationId}", id, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while reviewing the request." });
            }
        }

        // 7. Execute Disclosure & Generate SHA-256 Disclosure Evidence
        [HttpPost("requests/{id:guid}/disclose")]
        [HasPermission("DataSharing.Disclose")]
        public async Task<IActionResult> RecordDisclosure(Guid id, [FromBody] ExecuteDisclosureDto dto, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!TryGetContext(out var orgId, out var userId))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (success, message, disclosure) = await _service.RecordDisclosureAsync(orgId, id, userId, dto, ct);
                if (!success)
                    return BadRequest(new { success = false, message });

                return Ok(new { success = true, message, data = disclosure });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error recording disclosure for request {RequestId} in Org {OrganizationId}", id, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while recording the disclosure." });
            }
        }

        // 8. Record Recipient Acknowledgement on Disclosure Evidence
        [HttpPost("disclosures/{disclosureId:guid}/acknowledge")]
        [HasPermission("DataSharing.Disclose")]
        public async Task<IActionResult> AcknowledgeDisclosure(Guid disclosureId, [FromBody] AcknowledgeDisclosureDto dto, CancellationToken ct = default)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!TryGetContext(out var orgId, out _))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (success, message, disclosure) = await _service.AcknowledgeDisclosureAsync(orgId, disclosureId, dto, ct);
                if (!success)
                    return BadRequest(new { success = false, message });

                return Ok(new { success = true, message, data = disclosure });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error acknowledging disclosure {DisclosureId} in Org {OrganizationId}", disclosureId, orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while recording recipient acknowledgement." });
            }
        }

        // 9. Internal & External Sharing Register
        [HttpGet("register")]
        [HasPermission("DataSharing.View")]
        public async Task<IActionResult> GetSharingRegister(
            [FromQuery] string? sharingType,
            [FromQuery] string? search,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            if (!TryGetContext(out var orgId, out _))
                return Unauthorized(new { success = false, message = "Invalid security token." });

            try
            {
                var (items, totalCount) = await _service.GetSharingRegisterAsync(orgId, sharingType, search, page, pageSize, ct);
                return Ok(new { success = true, totalCount, page, pageSize, data = items });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching sharing register for Org {OrganizationId}", orgId);
                return StatusCode(500, new { success = false, message = "An unexpected error occurred while retrieving the sharing register." });
            }
        }
    }
}