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
    /// Step 3 of the Direct DB connector: column mapping suggestions for in-scope tables.
    /// Accepting a suggestion creates a SchemaFieldMapping (or sets a table's lookup key).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ColumnSuggestionsController : ControllerBase
    {
        private readonly IColumnSuggestionService _service;

        public ColumnSuggestionsController(IColumnSuggestionService service)
        {
            _service = service;
        }

        private bool TryGetOrganizationId(out Guid organizationId)
        {
            organizationId = Guid.Empty;
            var raw = User.FindFirst("OrganizationId")?.Value;
            return Guid.TryParse(raw, out organizationId);
        }

        private Guid? CurrentUserId =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult MissingOrg() => BadRequest(new { message = "OrganizationId claim missing in token." });

        /// <summary>Build or refresh suggestions. sample=false skips reading sample values (names only).</summary>
        [HttpPost("generate/{dataSourceId:guid}")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Generate(Guid dataSourceId, [FromQuery] bool sample = true, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.GenerateAsync(orgId, dataSourceId, sample, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> Get(
            [FromQuery] Guid dataSourceId,
            [FromQuery] Guid? tableScopeId,
            [FromQuery] ConfidenceTier? tier,
            [FromQuery] SuggestionStatus? status,
            [FromQuery] PersonalDataField? field,
            [FromQuery] string? search,
            CancellationToken ct = default)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (dataSourceId == Guid.Empty) return BadRequest(new { message = "dataSourceId is required." });

                return await Run(async () => Ok(await _service.GetAsync(
                    orgId, new ColumnSuggestionQuery(dataSourceId, tableScopeId, tier, status, field, search), ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Accept with Kavach's suggestion, or send overrides (field, action, mask, lookup key, retain).</summary>
        [HttpPost("{id:guid}/accept")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Accept(Guid id, [FromBody] AcceptColumnSuggestionRequest? request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.AcceptAsync(orgId, id, CurrentUserId, request ?? new AcceptColumnSuggestionRequest(), ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/reject")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Reject(Guid id, [FromBody] RejectColumnSuggestionRequest? request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.RejectAsync(orgId, id, CurrentUserId, request ?? new RejectColumnSuggestionRequest(null), ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/reopen")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> Reopen(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.ReopenAsync(orgId, id, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("accept-high-confidence/{dataSourceId:guid}")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> AcceptHighConfidence(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () => Ok(await _service.AcceptHighConfidenceAsync(orgId, dataSourceId, CurrentUserId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Set a table's lookup key by hand (checked against the live table).</summary>
        [HttpPut("tables/{tableScopeId:guid}/lookup-key")]
        [HasPermission("Mapping.Manage")]
        public async Task<IActionResult> SetLookupKey(Guid tableScopeId, [FromBody] SetLookupKeyRequest request, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var result = await _service.SetLookupKeyAsync(orgId, tableScopeId, request, ct);
                    return result == null ? NotFound() : Ok(result);
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>CSV for Excel: fill the Decision column (ACCEPT / REJECT) and the optional overrides, then import.</summary>
        [HttpGet("export/{dataSourceId:guid}")]
        [HasPermission("DataSource.View")]
        public async Task<IActionResult> Export(Guid dataSourceId, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                return await Run(async () =>
                {
                    var bytes = await _service.ExportCsvAsync(orgId, dataSourceId, ct);
                    return File(bytes, "text/csv; charset=utf-8", $"kavach-mapping-suggestions-{DateTime.UtcNow:yyyyMMdd}.csv");
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("import/{dataSourceId:guid}")]
        [HasPermission("Mapping.Manage")]
        [RequestSizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Import(Guid dataSourceId, IFormFile file, CancellationToken ct)
        {
            try
            {
                if (!TryGetOrganizationId(out var orgId)) return MissingOrg();
                if (file == null || file.Length == 0)
                    return BadRequest(new { message = "Upload the CSV file in the 'file' field." });
                if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                    return BadRequest(new { message = "Only .csv files are accepted. In Excel use Save As > CSV UTF-8." });

                return await Run(async () =>
                {
                    await using var stream = file.OpenReadStream();
                    return Ok(await _service.ImportCsvAsync(orgId, dataSourceId, CurrentUserId, stream, ct));
                });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>Maps service exceptions to HTTP codes. Messages are written by Kavach, never raw driver text.</summary>
        private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
        {
            try
            {
                return await action();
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
        }
    }
}
