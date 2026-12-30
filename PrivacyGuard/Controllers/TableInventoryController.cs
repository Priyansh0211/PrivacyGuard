using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Step 2 of the Direct DB connector: list a source's tables, show Kavach's suggestion
    /// (direct personal / linked personal / non-personal) and record the admin's scope decision.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class TableInventoryController : ControllerBase
    {
        private readonly ITableInventoryService _inventoryService;

        public TableInventoryController(ITableInventoryService inventoryService)
        {
            _inventoryService = inventoryService;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var raw = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(raw, out organizationId);
        }

        private Guid? CurrentUserId =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        /// <summary>Scan (or re-scan) one data source. Earlier decisions are kept.</summary>
        [HttpPost("scan/{dataSourceId:guid}")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> Scan(Guid dataSourceId, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var result = await _inventoryService.ScanAsync(orgId, dataSourceId, ct);
                return Ok(result);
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
                return UnprocessableEntity(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// Tables with suggestions and decisions. The summary counts cover the whole source
        /// (or all sources); the filters only narrow the items list.
        /// </summary>
        [HttpGet]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> Get(
            [FromQuery] Guid? dataSourceId,
            [FromQuery] TableCategory? category,
            [FromQuery] ScopeDecision? decision,
            [FromQuery] string? search,
            [FromQuery] bool includeMissing = false,
            [FromQuery] bool onlyNeedsReReview = false,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var result = await _inventoryService.GetAsync(
                    orgId,
                    new TableInventoryQuery(dataSourceId, category, decision, search, includeMissing, onlyNeedsReReview),
                    ct);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Set one table to InScope, OutOfScope (reason required) or back to Pending.</summary>
        [HttpPut("{id:guid}/decision")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Decide(Guid id, [FromBody] TableScopeDecisionRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var updated = await _inventoryService.DecideAsync(orgId, id, CurrentUserId, request, ct);
                return updated == null ? NotFound() : Ok(updated);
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

        /// <summary>Accept Kavach's suggestion for every Pending table of one source.</summary>
        [HttpPost("accept-suggestions/{dataSourceId:guid}")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> AcceptSuggestions(Guid dataSourceId, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var result = await _inventoryService.AcceptSuggestionsAsync(orgId, dataSourceId, CurrentUserId, ct);
                return Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
