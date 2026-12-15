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
    public class DataSourcesController : ControllerBase
    {
        private readonly IDataSourceService _dataSourceService;

        public DataSourcesController(IDataSourceService dataSourceService)
        {
            _dataSourceService = dataSourceService;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var raw = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(raw, out organizationId);
        }

        [HttpGet]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetAll([FromQuery] Guid? orgUnitId, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var list = await _dataSourceService.GetAllAsync(orgId, orgUnitId, ct);
            return Ok(list);
        }

        [HttpGet("{id:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var item = await _dataSourceService.GetByIdAsync(id, orgId, ct);
            return item == null ? NotFound() : Ok(item);
        }

        [HttpPost]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> Create([FromBody] CreateDataSourceRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var created = await _dataSourceService.CreateAsync(orgId, request, ct);
                return Ok(created);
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
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> Update(Guid id, [FromBody] UpdateDataSourceRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var updated = await _dataSourceService.UpdateAsync(id, orgId, request, ct);
                return updated == null ? NotFound() : Ok(updated);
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
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            var deleted = await _dataSourceService.DeleteAsync(id, orgId, ct);
            return deleted ? NoContent() : NotFound();
        }

        [HttpPost("{id:guid}/test-connection")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> TestConnection(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                var result = await _dataSourceService.TestConnectionAsync(id, orgId, ct);
                return Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }
    }
}