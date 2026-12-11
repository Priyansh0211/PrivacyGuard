using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace PrivacyGuard.Controllers
{
    [Route("api/dataprincipal")]
    [ApiController]
    [Authorize]
    public class DataPrincipalController : ControllerBase
    {
        private readonly IDataPrincipalService _dataPrincipalService;
        private readonly ApplicationDbContext _dbContext;
        private readonly IAccessScopeService _accessScopeService;

        public DataPrincipalController(
            IDataPrincipalService dataPrincipalService,
            ApplicationDbContext dbContext,
            IAccessScopeService accessScopeService)
        {
            _dataPrincipalService = dataPrincipalService;
            _dbContext = dbContext;
            _accessScopeService = accessScopeService;
        }

       
        private async Task<(bool IsValid, Guid OrgId, Guid UserId, string? CallerRole, Guid CallerUnitId)> GetCallerContextAsync()
        {
            var orgIdClaim = User.FindFirst("OrganizationId")?.Value;
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                              ?? User.FindFirst("UserId")?.Value;
            var callerRole = User.FindFirst(ClaimTypes.Role)?.Value;

            if (!Guid.TryParse(orgIdClaim, out var orgId) || orgId == Guid.Empty ||
                !Guid.TryParse(userIdClaim, out var userId) || userId == Guid.Empty)
            {
                return (false, Guid.Empty, Guid.Empty, null, Guid.Empty);
            }

            var liveOrgUnitId = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.UserId == userId && u.OrganizationId == orgId && u.IsActive)
                .Select(u => u.OrgUnitId)
                .FirstOrDefaultAsync();

            return (true, orgId, userId, callerRole, liveOrgUnitId ?? Guid.Empty);
        }

        // Non-admin user jiske paas koi unit nahi hai, wo kuch create nahi kar sakta
        private static bool IsUnitlessScopedCaller(string? role, Guid unitId) =>
            RoleGuard.IsBranchScoped(role, unitId) && unitId == Guid.Empty;

        // Org-wide roles jo organization ki kisi bhi unit mein Data Principal add kar sakte hain
        private static bool IsOrgWideRole(string? role) =>
            !string.IsNullOrWhiteSpace(role) &&
            (role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
             role.Equals("SystemAdmin", StringComparison.OrdinalIgnoreCase) ||
             role.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
             role.Equals("DPO", StringComparison.OrdinalIgnoreCase));

        // DP-UNIT-02: Target OrgUnitId resolve & scope validate karo
        private async Task<(bool IsAllowed, Guid? TargetUnitId, string ErrorMessage)> ResolveTargetOrgUnitAsync(
            Guid orgId, string? callerRole, Guid callerUnitId, Guid? requestedUnitId)
        {
            // 1. Body me unit na ho to caller ki DB wali unit fallback use karo
            if (!requestedUnitId.HasValue || requestedUnitId.Value == Guid.Empty)
            {
                if (IsUnitlessScopedCaller(callerRole, callerUnitId))
                    return (false, null, "You are not assigned to any branch.");

                Guid? defaultUnit = callerUnitId == Guid.Empty ? null : callerUnitId;
                return (true, defaultUnit, string.Empty);
            }

            var targetId = requestedUnitId.Value;

            // 2. Verify ki requested unit isi organization me exist karti hai aur active hai (dusri org par 403)
            var unitExistsInOrg = await _dbContext.OrgUnits
                .AsNoTracking()
                .AnyAsync(u => u.Id == targetId && u.OrganizationId == orgId && u.IsActive);

            if (!unitExistsInOrg)
                return (false, null, "Selected organization unit does not exist in your organization or is inactive.");

            // 3. Org-wide role (SuperAdmin, SystemAdmin, Admin, DPO) -> org ki koi bhi unit allowed
            if (IsOrgWideRole(callerRole))
                return (true, targetId, string.Empty);

            // 4. Baaki scoped roles -> GetAllowedUnitIdsAsync ka subtree (apni + niche ki units)
            if (callerUnitId == Guid.Empty)
                return (false, null, "You are not assigned to any branch.");

            var allowedUnits = await _accessScopeService.GetAllowedUnitIdsAsync(orgId,callerRole ,callerUnitId);
            if (allowedUnits == null || !allowedUnits.Contains(targetId))
                return (false, null, "You do not have permission to assign Data Principals outside your branch hierarchy.");

            return (true, targetId, string.Empty);
        }

        // ENDPOINT: Paginated List for Dashboard Grid
        [HttpGet]
        [HasPermission("DataPrincipal.View")]
        public async Task<IActionResult> GetDataPrincipals(
            [FromQuery] string search = "",
            [FromQuery] string classType = "",
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid) return Unauthorized();

            var result = await _dataPrincipalService.GetDataPrincipalsListAsync(
                ctx.OrgId, search, classType, page, pageSize, ctx.CallerRole, ctx.CallerUnitId);

            return Ok(result);
        }

        // ENDPOINT: Add Single Data Principal
        [HttpPost("add")]
        [HasPermission("DataPrincipal.Manage")]
        public async Task<IActionResult> AddDataPrincipal([FromBody] DataPrincipalDto request)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid) return Unauthorized();

            if (string.IsNullOrEmpty(request.Mobile) && string.IsNullOrEmpty(request.Email))
            {
                return BadRequest("At least Mobile or Email is required.");
            }

            // DP-UNIT-02 Fix: Requested OrgUnitId validate karo ya caller ki DB unit use karo
            var scopeResult = await ResolveTargetOrgUnitAsync(ctx.OrgId, ctx.CallerRole, ctx.CallerUnitId, request.OrgUnitId);
            if (!scopeResult.IsAllowed)
                return StatusCode(403, new { Message = scopeResult.ErrorMessage });

            var dataPrincipal = await _dataPrincipalService.CreateSingleDataPrincipalAsync(
                request, ctx.OrgId, scopeResult.TargetUnitId);

            return Ok(new
            {
                Message = "Data Principal added successfully",
                ReferenceId = dataPrincipal.ReferenceId,
                DataPrincipalId = dataPrincipal.DataPrincipalId,
                OrgUnitId = scopeResult.TargetUnitId
            });
        }

        // ENDPOINT: 360-Degree View Dashboard
        [HttpGet("{id}/360-view")]
        [HasPermission("DataPrincipal.View")]
        public async Task<IActionResult> Get360View(Guid id)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid) return Unauthorized();

            var viewData = await _dataPrincipalService.Get360ViewAsync(id, ctx.OrgId, ctx.CallerRole, ctx.CallerUnitId);

            if (viewData == null)
                return NotFound(new { Message = "Data Principal not found." });

            return Ok(viewData);
        }

        // ENDPOINT: Edit / Update Data Principal
        [HttpPut("{id}")]
        [HasPermission("DataPrincipal.Manage")]
        public async Task<IActionResult> UpdateDataPrincipal(Guid id, [FromBody] DataPrincipalDto request)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid) return Unauthorized();

            var success = await _dataPrincipalService.UpdateDataPrincipalAsync(id, request, ctx.OrgId, ctx.CallerRole, ctx.CallerUnitId);

            if (!success) return NotFound(new { Message = "Data Principal not found." });

            return Ok(new { Message = "Data Principal updated successfully." });
        }

        // ENDPOINT: Delete / Anonymize (Right to Erasure)
        [HttpDelete("{id}")]
        [HasPermission("DataPrincipal.Manage")]
        public async Task<IActionResult> DeleteDataPrincipal(Guid id)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid) return Unauthorized();

            // DPDP Act: Hard delete ki jagah Anonymize/Scramble kar rahe hain
            bool success;
            try
            {
                success = await _dataPrincipalService.AnonymizeDataPrincipalAsync(id, ctx.OrgId, ctx.CallerRole, ctx.CallerUnitId);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Message = ex.Message });
            }

            if (!success) return NotFound(new { Message = "Data Principal not found." });

            return Ok(new { Message = "Data Principal has been successfully anonymized as per Right to Erasure." });
        }

        // 1. GET: DATA PRINCIPAL COUNT (Dashboard Widget Ke Liye)
        [HttpGet("count")]
        [HasPermission("DataPrincipal.View")]
        public async Task<IActionResult> GetTotalCount([FromQuery] Guid? orgUnitId)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid)
                return Unauthorized(new { message = "Organization ID missing in token." });

            try
            {
                // Scoped user ko apni branch (subtree) ka count milta hai, doosri branch par 403
                var count = await _dataPrincipalService.GetTotalPrincipalsCountAsync(ctx.OrgId, orgUnitId, ctx.CallerRole, ctx.CallerUnitId);
                return Ok(new { totalCount = count });
            }
            catch (OrgUnitForbiddenException ex)
            {
                return StatusCode(403, new { message = ex.Message });
            }
        }

        // 2. POST: BULK IMPORT (CSV ya JSON Array data ke liye)
        [HttpPost("bulk-import")]
        [HasPermission("DataPrincipal.Manage")]
        public async Task<IActionResult> BulkImport([FromBody] List<DataPrincipalDto> request, [FromQuery] Guid? orgUnitId = null)
        {
            var ctx = await GetCallerContextAsync();
            if (!ctx.IsValid)
                return Unauthorized(new { message = "Organization ID missing in token." });

            if (request == null || request.Count == 0)
                return BadRequest(new { message = "No data provided for import. List is empty." });

            var targetRequestedUnit = orgUnitId ?? request.FirstOrDefault(r => r.OrgUnitId.HasValue)?.OrgUnitId;
            var scopeResult = await ResolveTargetOrgUnitAsync(ctx.OrgId, ctx.CallerRole, ctx.CallerUnitId, targetRequestedUnit);
            if (!scopeResult.IsAllowed)
                return StatusCode(403, new { message = scopeResult.ErrorMessage });

            var result = await _dataPrincipalService.BulkImportPrincipalsAsync(request, ctx.OrgId, scopeResult.TargetUnitId);

            return Ok(new
            {
                success = true,
                importedCount = result.SuccessCount,
                orgUnitId = scopeResult.TargetUnitId,
                message = result.Message
            });
        }
    }
}