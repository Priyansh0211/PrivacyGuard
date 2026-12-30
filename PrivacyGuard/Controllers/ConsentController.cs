using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Services;
using PrivacyGuard.Models;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ConsentController : ControllerBase
    {
        private readonly IConsentService _consentService;
        private readonly PolicyDecisionService _policyDecisionService;
        private readonly IAccessScopeService _scope;

        public ConsentController(IConsentService consentService, IAccessScopeService scope , PolicyDecisionService policyDecisionService)
        {
            _consentService = consentService;
            _scope = scope;
            _policyDecisionService = policyDecisionService;
        }

        // Staff in a branch see only people of their branch. A data principal is checked by ownership instead.
        private async Task<bool> StaffMaySeeAsync(Guid orgId, ScopedRecordKind kind, Guid id) =>
            await _scope.CanSeeAsync(orgId, await _scope.GetBranchScopeAsync(User), kind, id);

        private (bool isValid, Guid userId, Guid orgId, string userType) GetAuthContext()
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var orgIdStr = User.FindFirstValue("OrganizationId");
            var userType = User.FindFirstValue("UserType") ?? string.Empty;

            if (Guid.TryParse(userIdStr, out var userId) && Guid.TryParse(orgIdStr, out var orgId))
            {
                return (true, userId, orgId, userType);
            }

            return (false, Guid.Empty, Guid.Empty, string.Empty);
        }

        private bool HasAnyPermission(params string[] requiredPermissions)
        {
            var userPermissions = User.FindAll("Permission").Select(c => c.Value);
            return userPermissions.Any(p => requiredPermissions.Contains(p, StringComparer.OrdinalIgnoreCase));
        }

        // ================= GET APIs =================

        [HttpGet("records")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetConsentRecords(
            [FromQuery] string? reference,
            [FromQuery] string? status,
            [FromQuery] string? purpose,
            [FromQuery] string? channel,
            [FromQuery] DateTime? fromDate,
            [FromQuery] DateTime? toDate,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();
                var scope = await _scope.GetBranchScopeAsync(User);

                // With ?page= one page comes back: { items, totalCount, page, pageSize, totalPages }.
                if (page.HasValue)
                    return Ok(await _consentService.GetFilteredRecordsPageAsync(
                        auth.orgId, reference, status, purpose, channel, fromDate, toDate, page, pageSize, scope, search));

                var records = await _consentService.GetFilteredRecordsAsync(
                    auth.orgId, reference, status, purpose, channel, fromDate, toDate, scope);

                return Ok(records);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Dashboard numbers (total, active, purposes, last N months) without loading every record.
        // purposes = how many purposes to return, biggest first (default 6); 0 = all of them.
        [HttpGet("stats")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetConsentStats([FromQuery] int months = 6, [FromQuery] int purposes = 6)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                return Ok(await _consentService.GetStatsAsync(auth.orgId, months, await _scope.GetBranchScopeAsync(User), purposes));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("record/{id}")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetConsentRecordById(Guid id)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!await StaffMaySeeAsync(auth.orgId, ScopedRecordKind.ConsentRecord, id))
                    return NotFound("Consent record not found.");

                var consentRecord = await _consentService.GetConsentRecordByIdAsync(id, auth.orgId);
                if (consentRecord == null) return NotFound("Consent record not found.");

                return Ok(consentRecord);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Line 58: Customer (Consent.ReadPublic) + Admin (Consent.View) dono allow
        [HttpGet("purposes")]
        public async Task<IActionResult> GetPurposes()
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!HasAnyPermission("Consent.View", "Consent.ReadPublic"))
                    return Forbid();

                var purposes = await _consentService.GetPurposesAsync(auth.orgId);
                return Ok(purposes);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Line 69: Customer (Consent.ReadPublic + Ownership check) + Admin (Consent.View)
        [HttpGet("latest/{dataPrincipalId}")]
        public async Task<IActionResult> GetLatestConsent(Guid dataPrincipalId)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!HasAnyPermission("Consent.View", "Consent.ReadPublic"))
                    return Forbid();

                // USR-03..07: Customer sirf apna hi latest consent dekh sakta hai
                if (auth.userType == "DataPrincipal" && dataPrincipalId != auth.userId)
                    return Forbid();
                if (auth.userType != "DataPrincipal" && !await StaffMaySeeAsync(auth.orgId, ScopedRecordKind.DataPrincipal, dataPrincipalId))
                    return NotFound("No records found.");

                var consent = await _consentService.GetLatestConsentAsync(dataPrincipalId, auth.orgId);
                if (consent == null) return NotFound("No records found.");

                return Ok(consent);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Line 82: Customer (Consent.ReadPublic + Ownership check) + Admin (Consent.View)
        [HttpGet("history/{dataPrincipalId}")]
        public async Task<IActionResult> GetHistory(Guid dataPrincipalId)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!HasAnyPermission("Consent.View", "Consent.ReadPublic"))
                    return Forbid();

                // USR-03..07: Customer sirf apni hi consent history dekh sakta hai
                if (auth.userType == "DataPrincipal" && dataPrincipalId != auth.userId)
                    return Forbid();
                if (auth.userType != "DataPrincipal" && !await StaffMaySeeAsync(auth.orgId, ScopedRecordKind.DataPrincipal, dataPrincipalId))
                    return Ok(Array.Empty<object>());

                var history = await _consentService.GetHistoryAsync(dataPrincipalId, auth.orgId);
                return Ok(history);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("categories")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetCategories()
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var categories = await _consentService.GetCategoriesAsync(auth.orgId);
                return Ok(categories);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("processors")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetProcessors()
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var processors = await _consentService.GetProcessorsAsync(auth.orgId);
                return Ok(processors);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("purposes/{id}/history")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> GetPurposeHistory(Guid id)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var history = await _consentService.GetPurposeHistoryAsync(id, auth.orgId);
                return Ok(history);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // ================= POST & PUT APIs =================

        // Line 128: Customer (Consent.CreatePublic + Ownership check) + Admin (Consent.Manage)
        [HttpPost("record")]
        public async Task<IActionResult> RecordConsent([FromBody] CreateConsentRequestDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!HasAnyPermission("Consent.Manage", "Consent.CreatePublic"))
                    return Forbid();

                // USR-03..07: Customer sirf apne DataPrincipalId par hi consent de sakta hai
                if (auth.userType == "DataPrincipal")
                {
                    if (request.DataPrincipalId == Guid.Empty)
                        request.DataPrincipalId = auth.userId;
                    else if (request.DataPrincipalId != auth.userId)
                        return Forbid();
                }
                else if (!await StaffMaySeeAsync(auth.orgId, ScopedRecordKind.DataPrincipal, request.DataPrincipalId))
                {
                    return BadRequest(new { Error = "This person is not in your branch." });
                }

                var result = await _consentService.RecordConsentAsync(request, auth.orgId);
                if (!result.IsSuccess) return BadRequest(new { Error = result.Message });

                return Ok(new { Message = result.Message, ReceiptId = result.ReceiptId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Line 141: Customer (Consent.CreatePublic + Ownership check) + Admin (Consent.Manage)

        // Read-only policy evaluation endpoint. Processing systems should call this before
        // performing a purpose-scoped operation; REVIEW is intentionally not a permit.
        [HttpPost("policy/evaluate")]
        [HasPermission("Consent.View")]
        public async Task<IActionResult> EvaluatePolicy([FromBody] PolicyDecisionRequestDto request, CancellationToken cancellationToken)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (auth.userType == "DataPrincipal" && request.DataPrincipalId != auth.userId)
                    return Forbid();

                var result = await _policyDecisionService.EvaluateAsync(auth.orgId, request, cancellationToken);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("withdraw/{consentRecordId}")]
        public async Task<IActionResult> WithdrawConsent(Guid consentRecordId)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                if (!HasAnyPermission("Consent.Manage", "Consent.CreatePublic"))
                    return Forbid();

                Guid? requiredOwnerId = auth.userType == "DataPrincipal" ? auth.userId : null;
                if (requiredOwnerId == null && !await StaffMaySeeAsync(auth.orgId, ScopedRecordKind.ConsentRecord, consentRecordId))
                    return NotFound("Consent record not found.");

                var success = await _consentService.WithdrawConsentAsync(consentRecordId, auth.orgId, requiredOwnerId);
                if (!success) return NotFound("Consent record not found.");

                return Ok(new { Message = "Consent withdrawn successfully. New version generated." });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("add-purpose")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> AddPurpose([FromBody] CreatePurposeDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var purpose = await _consentService.CreatePurposeAsync(request, auth.orgId);
                return Ok(new { Message = "Complex Purpose added successfully", PurposeId = purpose.ConsentPurposeId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("categories")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> AddCategory([FromBody] CreateDataCategoryDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var category = await _consentService.AddCategoryAsync(request, auth.orgId);
                return Ok(new { Message = "Data Category added successfully", CategoryId = category.DataCategoryId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("processors")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> AddProcessor([FromBody] CreateDataProcessorDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var processor = await _consentService.AddProcessorAsync(request, auth.orgId);
                return Ok(new { Message = "Data Processor added successfully", ProcessorId = processor.DataProcessorId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("purposes/{id}")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> EditPurpose(Guid id, [FromBody] CreatePurposeDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var updatedPurpose = await _consentService.EditPurposeAsync(id, request, auth.orgId);
                if (updatedPurpose == null) return NotFound("Purpose not found.");

                return Ok(new { Message = "Purpose updated successfully (new version created)", PurposeId = updatedPurpose.ConsentPurposeId });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("categories/{id}")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> EditCategory(Guid id, [FromBody] CreateDataCategoryDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var category = await _consentService.EditCategoryAsync(id, request, auth.orgId);
                if (category == null) return NotFound("Category not found.");

                return Ok(category);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPut("processors/{id}")]
        [HasPermission("Consent.Manage")]
        public async Task<IActionResult> EditProcessor(Guid id, [FromBody] CreateDataProcessorDto request)
        {
            try
            {
                var auth = GetAuthContext();
                if (!auth.isValid) return Unauthorized();

                var processor = await _consentService.EditProcessorAsync(id, request, auth.orgId);
                if (processor == null) return NotFound("Processor not found.");

                return Ok(processor);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}