using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.Filters;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.Security.Claims;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ComplianceJobsController : ControllerBase
    {
        private readonly IComplianceJobService _jobService;
        private readonly IDsarExportService _dsarExport;
        private readonly IErasureCertificateService _certificates;
        private readonly IAuditService _auditService;
        private readonly ILogger<ComplianceJobsController> _logger;
        private readonly IAccessScopeService _scope;

        public ComplianceJobsController(IComplianceJobService jobService, IDsarExportService dsarExport,
            IErasureCertificateService certificates, IAuditService auditService, ILogger<ComplianceJobsController> logger,
            IAccessScopeService scope)
        {
            _scope = scope;
            _jobService = jobService;
            _dsarExport = dsarExport;
            _certificates = certificates;
            _auditService = auditService;
            _logger = logger;
        }

        private string? GetClientIpAddress()
        {
            var remoteIpAddress = HttpContext.Connection.RemoteIpAddress;
            if (remoteIpAddress?.IsIPv4MappedToIPv6 == true)
                remoteIpAddress = remoteIpAddress.MapToIPv4();
            return remoteIpAddress?.ToString();
        }

        // Download ka audit pehle likho, file baad mein do: audit fail hua to file nahi jaayegi.
        private Task AuditDownloadAsync(Guid organizationId, Guid? userId, string action, Guid jobId, object details, CancellationToken ct) =>
            _auditService.RecordComplianceEventAsync(
                userId,
                organizationId,
                User.FindFirstValue(ClaimTypes.Email) ?? userId?.ToString() ?? "Unknown",
                User.FindFirstValue(ClaimTypes.Role) ?? "Unknown",
                GetClientIpAddress(),
                action,
                jobId,
                details,
                ct);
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

        // Branch users work only on jobs of people in their branch (404 for others, as if the job were not there).
        private async Task<bool> MaySeeJobAsync(Guid orgId, Guid jobId, CancellationToken ct) =>
            await _scope.CanSeeAsync(orgId, await _scope.GetBranchScopeAsync(User), ScopedRecordKind.ComplianceJob, jobId, ct);

        [HttpGet]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> GetAll(
            [FromQuery] ComplianceJobStatus? status,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                var scope = await _scope.GetBranchScopeAsync(User);
                // With ?page= one page comes back: { items, totalCount, page, pageSize, totalPages }.
                if (page.HasValue)
                    return Ok(await _jobService.GetPageByOrganizationAsync(orgId, status, search, page, pageSize, scope, ct));

                var jobs = await _jobService.GetByOrganizationAsync(orgId, scope, status, ct);
                return Ok(jobs);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpGet("{id:guid}")]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                var job = await _jobService.GetByIdAsync(id, orgId, ct);
                return job == null ? NotFound() : Ok(job);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("dry-run")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> CreateAndDryRun([FromBody] CreateComplianceJobRequest request, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                // A branch user may start a job only for a person (or a request) of their own branch.
                var scope = await _scope.GetBranchScopeAsync(User);
                if (!scope.IsWholeOrganization)
                {
                    if (request.DataPrincipalId == null && request.SourceRequestId == null)
                        return BadRequest(new { message = "Only organisation-wide users (Admin, DPO) can start a job that is not for one person." });
                    if (request.DataPrincipalId.HasValue
                        && !await _scope.CanSeeAsync(orgId, scope, ScopedRecordKind.DataPrincipal, request.DataPrincipalId.Value, ct))
                        return NotFound(new { message = "Data principal not found." });
                    if (request.SourceRequestId.HasValue
                        && !await _scope.CanSeeAsync(orgId, scope, ScopedRecordKind.PrivacyRequest, request.SourceRequestId.Value, ct))
                        return NotFound(new { message = "Privacy request not found." });
                }

                try
                {
                    var job = await _jobService.CreateAndDryRunAsync(orgId, request, userId, ct);
                    return Ok(job);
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
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/approve")]
        [HasPermission("ComplianceJob.Approve")]
        public async Task<IActionResult> ApproveAndQueue(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId) || !userId.HasValue)
                    return BadRequest(new { message = "Valid UserId and OrganizationId claims are required." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                try
                {
                    var job = await _jobService.ApproveAndQueueAsync(id, orgId, userId.Value, ct);
                    return job == null ? NotFound() : Ok(job);
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/cancel")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                try
                {
                    var job = await _jobService.CancelAsync(id, orgId, ct);
                    return job == null ? NotFound() : Ok(job);
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/retry")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                try
                {
                    var job = await _jobService.RetryAsync(id, orgId, ct);
                    return job == null ? NotFound() : Ok(job);
                }
                catch (InvalidOperationException ex)
                {
                    return Conflict(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// Step 9: download the result of a finished DsarExport job as one ZIP (README.txt, data.json, CSVs).
        /// It holds personal data, so only DPO-level users (ComplianceJob.Approve) can download it.
        /// </summary>
        [HttpGet("{id:guid}/dsar-export")]
        [HasPermission("ComplianceJob.Approve")]
        public async Task<IActionResult> DownloadDsarExport(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                try
                {
                    var file = await _dsarExport.BuildDownloadAsync(orgId, id, ct);
                    await AuditDownloadAsync(orgId, userId, "DsarExportDownloaded", id, new
                    {
                        JobId = id,
                        file.FileName,
                        SizeBytes = file.Content.Length,
                        ZipSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Content)).ToLowerInvariant()
                    }, ct);
                    _logger.LogInformation("DSAR export of job {JobId} downloaded by user {UserId} (organization {OrganizationId}).",
                        id, userId, orgId);
                    return File(file.Content, "application/zip", file.FileName);
                }
                catch (KeyNotFoundException)
                {
                    return NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Conflict(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>
        /// Step 10: PDF certificate of a finished Erasure or RetentionSweep job. The X-Content-Hash header carries
        /// the same SHA-256 that is printed on the certificate.
        /// </summary>
        [HttpGet("{id:guid}/certificate")]
        [HasPermission("ComplianceJob.View")]
        public async Task<IActionResult> DownloadCertificate(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                if (!await MaySeeJobAsync(orgId, id, ct))
                    return NotFound();
                try
                {
                    var file = await _certificates.BuildAsync(orgId, id, ct);
                    await AuditDownloadAsync(orgId, userId, "ErasureCertificateDownloaded", id, new
                    {
                        JobId = id,
                        file.FileName,
                        file.ContentHash
                    }, ct);
                    Response.Headers["X-Content-Hash"] = file.ContentHash;
                    return File(file.Content, "application/pdf", file.FileName);
                }
                catch (KeyNotFoundException)
                {
                    return NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Conflict(new { message = ex.Message });
                }
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        // Manual trigger endpoint for Swagger testing alongside background worker
        [HttpPost("run-due")]
        [HasPermission("ComplianceJob.Run")]
        public async Task<IActionResult> RunDueJobs([FromQuery] int batchSize = 10, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out _))
                    return BadRequest(new { message = "OrganizationId claim missing in token." });

                batchSize = Math.Clamp(batchSize, 1, 50);

                // Sirf caller ki organization ke jobs
                var processed = await _jobService.ProcessDueJobsAsync($"m-{Guid.NewGuid():N}", batchSize, ct, organizationId: orgId);
                return Ok(new { processedCount = processed });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}