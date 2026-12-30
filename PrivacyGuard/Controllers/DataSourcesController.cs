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
    public class DataSourcesController : ControllerBase
    {
        private readonly IDataSourceService _dataSourceService;
        private readonly IApiBridgeService _apiBridge;

        public DataSourcesController(IDataSourceService dataSourceService, IApiBridgeService apiBridge)
        {
            _dataSourceService = dataSourceService;
            _apiBridge = apiBridge;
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
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var list = await _dataSourceService.GetAllAsync(orgId, orgUnitId, ct);
                return Ok(list);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var item = await _dataSourceService.GetByIdAsync(id, orgId, ct);
                return item == null ? NotFound() : Ok(item);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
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
            catch (Exception ex)
            {
                return this.HandleException(ex);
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
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpDelete("{id:guid}")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var deleted = await _dataSourceService.DeleteAsync(id, orgId, ct);
                return deleted ? NoContent() : NotFound();
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// Step 8: the databases this login may open on a server, marked when Kavach already has them.
        /// Body: dbType + host/port/trustServerCertificate/discovery, or dbType + fromDataSourceId (reuse a saved login).
        /// </summary>
        [HttpPost("discover-databases")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> DiscoverDatabases([FromBody] DiscoverDatabasesRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                return Ok(await _dataSourceService.DiscoverDatabasesAsync(orgId, request, ct));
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

        /// <summary>Step 8: one Direct DB data source per chosen database of one server (max 50). Per-database results.</summary>
        [HttpPost("bulk")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> CreateBulk([FromBody] BulkCreateDataSourcesRequest request, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                return Ok(await _dataSourceService.CreateBulkAsync(orgId, request, ct));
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

        /// <summary>
        /// API Bridge: creates a new signing secret for the requests Kavach sends to the source system.
        /// The old secret stops working at once. The new one is shown only in this answer.
        /// </summary>
        [HttpPost("{id:guid}/api-bridge/secret")]
        [HasPermission("DataSource.Manage")]
        public async Task<IActionResult> RotateApiBridgeSecret(Guid id, CancellationToken ct)
        {
            if (!TryGetOrganizationId(out var orgId))
                return BadRequest(new { message = "OrganizationId claim missing in token." });

            try
            {
                return Ok(await _apiBridge.RotateSecretAsync(orgId, id, ct));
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
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}