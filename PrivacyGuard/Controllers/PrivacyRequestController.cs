using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System;
using System.Security.Claims;
using System.Threading.Tasks;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PrivacyRequestController : ControllerBase
    {
        private readonly IPrivacyRequestService _service;
        private readonly IAccessScopeService _scope;

        public PrivacyRequestController(IPrivacyRequestService service, IAccessScopeService scope)
        {
            _service = service;
            _scope = scope;
        }

        // Helper: Token se OrganizationId nikalne ke liye
        // Branch users work only on requests of people in their branch (404 for others).
        private async Task<bool> MaySeeRequestAsync(Guid orgId, Guid requestId) =>
            await _scope.CanSeeAsync(orgId, await _scope.GetBranchScopeAsync(User), ScopedRecordKind.PrivacyRequest, requestId);

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var claim = User.FindFirst("OrganizationId");
            return claim != null && Guid.TryParse(claim.Value, out organizationId);
        }

        // Helper: Token se DataPrincipalId nikalne ke liye (body/URL par bharosa nahi)
        private bool TryGetDataPrincipalId(out Guid dataPrincipalId)
        {
            dataPrincipalId = Guid.Empty;
            var claimValue = User.FindFirstValue("DataPrincipalId")
                             ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
            return !string.IsNullOrWhiteSpace(claimValue) && Guid.TryParse(claimValue, out dataPrincipalId);
        }

        // API 1: User Request Raise karega (DataPrincipalId strictly token se aayega)
        [HttpPost("raise")]
        [HasPermission("PrivacyRequest.CreatePublic")]
        public async Task<IActionResult> RaiseRequest([FromBody] CreatePrivacyRequestDto dto)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId) || !TryGetDataPrincipalId(out var dataPrincipalId))
                    return Forbid();

                dto.DataPrincipalId = dataPrincipalId.ToString();

                try
                {
                    var result = await _service.RaiseRequestAsync(dto, orgId);
                    return Ok(new { Message = "Privacy request submitted successfully.", RequestId = result.RequestId });
                }
                catch (ArgumentException ex)
                {
                    return BadRequest(new { success = false, message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // API 2: Admin/DPO Request Resolve karega
        [HttpPut("resolve/{id:guid}")]
        [HasPermission("PrivacyRequest.Manage")]
        public async Task<IActionResult> ResolveRequest(Guid id, [FromBody] ResolvePrivacyRequestDto dto)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Forbid();

                if (!await MaySeeRequestAsync(orgId, id))
                    return NotFound(new { Message = "Privacy request not found." });
                bool success;
                try
                {
                    success = await _service.ResolveRequestAsync(id, dto, orgId);
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new { Message = ex.Message });
                }

                if (!success)
                    return NotFound(new { Message = "Privacy request not found." });

                return Ok(new { Message = "Privacy request resolved successfully." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // API 3A: Recommended route — bina URL ID ke token se apni requests dekhe
        [HttpGet("my-requests")]
        [HasPermission("PrivacyRequest.ReadPublic")]
        public async Task<IActionResult> GetMyRequestsFromToken()
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId) || !TryGetDataPrincipalId(out var dataPrincipalId))
                    return Forbid();

                var requests = await _service.GetMyRequestsAsync(dataPrincipalId.ToString(), orgId);
                return Ok(requests);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // API 3B: Backward-compatible route — agar URL mein ID aaye toh owner match mandatory hai
        [HttpGet("my-requests/{dataPrincipalId}")]
        [HasPermission("PrivacyRequest.ReadPublic")]
        public async Task<IActionResult> GetMyRequests(string dataPrincipalId)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId) || !TryGetDataPrincipalId(out var tokenPrincipalId))
                    return Forbid();

                if (!Guid.TryParse(dataPrincipalId, out var routePrincipalId) || routePrincipalId != tokenPrincipalId)
                    return Forbid();

                var requests = await _service.GetMyRequestsAsync(tokenPrincipalId.ToString(), orgId);
                return Ok(requests);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // API 4: Admin Dashboard Filter & List
        [HttpGet]
        [HasPermission("PrivacyRequest.View")]
        public async Task<IActionResult> GetRequests(
            [FromQuery] string? search,
            [FromQuery] string? status,
            [FromQuery] string? type,
            [FromQuery] bool overdueOnly = false,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Forbid();

                if (status == "Any status") status = null;
                if (type == "Any right") type = null;

                var result = await _service.GetFilteredRequestsAsync(orgId, search, status, type, overdueOnly, page, pageSize, await _scope.GetBranchScopeAsync(User));

                return Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // API 5: Get Single Privacy Request Details for Admin
        // POST /api/PrivacyRequest/{id}/compliance-job  body: { "targetDataSourceIds": [] } (optional)
        // Erasure -> erasure job, Access/Portability -> data export job. The job starts as a dry run and still
        // needs approval (ComplianceJob.Approve) like any other job. When it completes, the request becomes Fulfilled.
        [HttpPost("{id:guid}/compliance-job")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> StartComplianceJob(Guid id, [FromBody] StartComplianceJobFromRequestDto? body, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Forbid();

                Guid? userId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
                if (!await MaySeeRequestAsync(orgId, id))
                    return NotFound(new { message = "Privacy request not found." });

                try
                {
                    var job = await _service.StartComplianceJobAsync(id, orgId, userId, body?.TargetDataSourceIds, ct);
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
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id:guid}/detail")]
        [HasPermission("PrivacyRequest.View")]
        public async Task<IActionResult> GetRequestDetail(Guid id)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return Forbid();

                if (!await MaySeeRequestAsync(orgId, id))
                    return NotFound(new { Message = "Privacy request not found." });
                var detail = await _service.GetRequestDetailsAsync(id, orgId);

                if (detail == null)
                    return NotFound(new { Message = "Privacy request not found." });

                return Ok(detail);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}