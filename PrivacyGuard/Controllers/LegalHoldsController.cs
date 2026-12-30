using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class LegalHoldsController : ControllerBase
    {
        private readonly ILegalHoldService _legalHoldService;

        public LegalHoldsController(ILegalHoldService legalHoldService)
        {
            _legalHoldService = legalHoldService;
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
        public async Task<IActionResult> GetAll([FromQuery] bool activeOnly = true, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var holds = await _legalHoldService.GetAllByOrganizationAsync(orgId, activeOnly, ct);
                return Ok(holds);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("by-principal/{dataPrincipalId:guid}")]
        public async Task<IActionResult> GetByPrincipal(Guid dataPrincipalId, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var holds = await _legalHoldService.GetActiveByPrincipalAsync(dataPrincipalId, orgId, ct);
                return Ok(holds);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost]
        public async Task<IActionResult> PlaceHold([FromBody] PlaceLegalHoldRequest request, CancellationToken ct)
        {
            if (!TryGetContext(out var orgId, out var userId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var created = await _legalHoldService.PlaceHoldAsync(orgId, userId, request, ct);
                return Ok(created);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/release")]
        public async Task<IActionResult> ReleaseHold(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var released = await _legalHoldService.ReleaseHoldAsync(id, orgId, userId, ct);
                return released == null ? NotFound() : Ok(released);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}