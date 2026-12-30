using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PrincipalIdentityMapsController : ControllerBase
    {
        private readonly IPrincipalIdentityMapService _identityMapService;

        public PrincipalIdentityMapsController(IPrincipalIdentityMapService identityMapService)
        {
            _identityMapService = identityMapService;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var raw = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(raw, out organizationId);
        }

        [HttpPost]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> Link([FromBody] LinkPrincipalIdentityRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var linked = await _identityMapService.LinkAsync(orgId, request, ct);
                return Ok(linked);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("by-principal/{dataPrincipalId:guid}")]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> GetByPrincipal(Guid dataPrincipalId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var items = await _identityMapService.GetByPrincipalAsync(dataPrincipalId, orgId, ct);
                return Ok(items);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("resolve/{dataSourceId:guid}")]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> ResolveByExternalKey(
            Guid dataSourceId,
            [FromQuery] string externalKey,
            CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var resolved = await _identityMapService.ResolveByExternalKeyAsync(dataSourceId, orgId, externalKey, ct);
                return resolved == null ? NotFound() : Ok(resolved);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpDelete("{id:guid}")]
        [HasPermission("IdentityMap.Manage")]
        public async Task<IActionResult> Unlink(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var removed = await _identityMapService.UnlinkAsync(id, orgId, ct);
                return removed ? NoContent() : NotFound();
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}