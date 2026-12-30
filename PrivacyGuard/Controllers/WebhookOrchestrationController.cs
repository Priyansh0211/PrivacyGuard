using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using System.Security.Claims;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers;

[ApiController]
[Route("api/webhooks")]
public class WebhookOrchestrationController : ControllerBase
{
    private readonly IConsentWithdrawalOrchestrator _orchestrator;
    private readonly ApplicationDbContext _db;

    public WebhookOrchestrationController(
        IConsentWithdrawalOrchestrator orchestrator,
        ApplicationDbContext db)
    {
        _orchestrator = orchestrator;
        _db = db;
    }

    private bool TryGetOrgAndPrincipal(out Guid orgId, out Guid? principalId)
    {
        orgId = Guid.Empty;
        principalId = null;

        if (!Guid.TryParse(User.FindFirstValue("OrganizationId"), out orgId) || orgId == Guid.Empty)
            return false;

        var userType = User.FindFirstValue("UserType");
        if (string.Equals(userType, "DataPrincipal", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var dpId))
        {
            principalId = dpId;
        }

        return true;
    }

    /// <summary>
    /// #3 & #4 Orchestrated Consent Withdrawal (supports both Full and Granular Purpose withdrawal).
    /// </summary>
    [HttpPost("consent/{consentRecordId:guid}/withdraw")]
    [Authorize]
    public async Task<IActionResult> WithdrawWithOrchestration(
        Guid consentRecordId,
        [FromBody] WithdrawConsentRequestDto? request,
        CancellationToken ct)
    {
        try
        {
            if (!TryGetOrgAndPrincipal(out var orgId, out var principalId))
                return Unauthorized(new { message = "Invalid security token." });

            var result = await _orchestrator.OrchestrateWithdrawalAsync(
                consentRecordId, orgId, request, principalId, ct);

            if (!result.IsSuccess)
                return BadRequest(new { message = result.Message });

            return Ok(result);
        }
        catch (Exception ex)
        {
            return this.HandleException(ex);
        }
    }

    /// <summary>
    /// #6 Level-2 Downstream Processor Acknowledgement Callback.
    /// Called by client ERP/CRM/Vendor after halting data processing for the withdrawn consent.
    /// </summary>
    [HttpPost("ack")]
    [AllowAnonymous]
    public async Task<IActionResult> AcknowledgeWithdrawal(
        [FromBody] ProcessorAckRequestDto ack,
        CancellationToken ct)
    {
        try
        {
            var signature = Request.Headers["X-Kavach-Signature"].FirstOrDefault();
            var (isSuccess, message) = await _orchestrator.RecordProcessorAcknowledgementAsync(ack, signature, ct);

            if (!isSuccess)
                return BadRequest(new { success = false, message });

            return Ok(new { success = true, message });
        }
        catch (Exception ex)
        {
            return this.HandleException(ex);
        }
    }

    /// <summary>
    /// #7 Tamper-evident Audit Evidence for a specific withdrawal & all downstream processor acks.
    /// </summary>
    [HttpGet("consent/{consentRecordId:guid}/evidence")]
    [Authorize]
    [HasPermission("Audit.View")]
    public async Task<IActionResult> GetWithdrawalAuditEvidence(
        Guid consentRecordId,
        CancellationToken ct)
    {
        try
        {
            if (!TryGetOrgAndPrincipal(out var orgId, out _))
                return Unauthorized(new { message = "Invalid security token." });

            var evidence = await _orchestrator.GetAuditEvidenceAsync(consentRecordId, orgId, ct);
            if (evidence is null)
                return NotFound(new { message = "Consent record not found." });

            return Ok(evidence);
        }
        catch (Exception ex)
        {
            return this.HandleException(ex);
        }
    }

    /// <summary>
    /// #5 & #6 Admin / DPO Monitoring Queue: View Pending, Retrying, Dispatched, Acknowledged & FailedPermanent dispatches.
    /// </summary>
    [HttpGet("dispatches")]
    [Authorize]
    [HasPermission("Audit.View")]
    public async Task<IActionResult> GetDispatches(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        try
        {
            if (!TryGetOrgAndPrincipal(out var orgId, out _))
                return Unauthorized(new { message = "Invalid security token." });

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var query = _db.ConsentWithdrawalDispatches
                .AsNoTracking()
                .Include(d => d.DataProcessor)
                .Where(d => d.OrganizationId == orgId);

            if (!string.IsNullOrWhiteSpace(status))
                query = query.Where(d => d.Status == status.Trim());

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(d => d.CreatedAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(d => new
                {
                    d.DispatchId,
                    d.EventId,
                    d.ConsentRecordId,
                    d.DataPrincipalId,
                    ProcessorName = d.DataProcessor != null ? d.DataProcessor.LegalName : "Unknown",
                    ProcessorCode = d.DataProcessor != null ? d.DataProcessor.Code : "",
                    d.Status,
                    d.AttemptCount,
                    d.MaxAttempts,
                    d.LastHttpStatusCode,
                    d.NextAttemptAtUtc,
                    d.DeliveredAtUtc,
                    d.AcknowledgedAtUtc,
                    d.ProcessorAckReference,
                    d.LastErrorMessage,
                    d.CreatedAtUtc
                })
                .ToListAsync(ct);

            return Ok(new { totalCount, page, pageSize, items });
        }
        catch (Exception ex)
        {
            return this.HandleException(ex);
        }
    }
}