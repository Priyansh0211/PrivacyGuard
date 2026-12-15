using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class SchemaFieldMappingsController : ControllerBase
    {
        private readonly ISchemaFieldMappingService _mappingService;

        public SchemaFieldMappingsController(ISchemaFieldMappingService mappingService)
        {
            _mappingService = mappingService;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var raw = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(raw, out organizationId);
        }

        [HttpGet("discover/{dataSourceId:guid}")]
        [HasPermission("Mapping.Manage")] // was "SchemaFieldMapping.Manage", which is never seeded, so every call got 403
        public async Task<IActionResult> DiscoverColumns(Guid dataSourceId,[FromQuery] string? schema,[FromQuery] string? table,CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var columns = await _mappingService.DiscoverColumnsAsync(dataSourceId, orgId, schema, table, ct);
                return Ok(columns);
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

        [HttpGet("by-datasource/{dataSourceId:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetByDataSource(Guid dataSourceId,[FromQuery] bool includeInactive = false,CancellationToken ct = default)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var list = await _mappingService.GetByDataSourceAsync(dataSourceId, orgId, includeInactive, ct);
            return Ok(list);
        }

        [HttpGet("by-inventory/{dataInventoryId:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetByDataInventory(Guid dataInventoryId, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var list = await _mappingService.GetByDataInventoryAsync(dataInventoryId, orgId, ct);
            return Ok(list);
        }

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var item = await _mappingService.GetByIdAsync(id, orgId, ct);
            return item == null ? NotFound() : Ok(item);
        }

        [HttpPost]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Create([FromBody] CreateSchemaFieldMappingRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var created = await _mappingService.CreateAsync(orgId, request, ct);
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
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpPut("{id:guid}")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Update(Guid id, [FromBody] UpdateSchemaFieldMappingRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var updated = await _mappingService.UpdateAsync(id, orgId, request, ct);
                return updated == null ? NotFound() : Ok(updated);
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
        }

        [HttpDelete("{id:guid}")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var removed = await _mappingService.DeactivateAsync(id, orgId, ct);
            return removed ? NoContent() : NotFound();
        }
    }
}