using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class ErasureCertificateService : IErasureCertificateService
    {
        private readonly IComplianceJobRepository _jobRepository;
        private readonly ITenantRepository _tenants;
        private readonly IUserRepository _users;
        private readonly IMappingVersionRepository _mappingVersions;

        public ErasureCertificateService(
            IComplianceJobRepository jobRepository,
            ITenantRepository tenants,
            IUserRepository users,
            IMappingVersionRepository mappingVersions)
        {
            _jobRepository = jobRepository;
            _tenants = tenants;
            _users = users;
            _mappingVersions = mappingVersions;
        }

        public async Task<ErasureCertificateFile> BuildAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken)
                      ?? throw new KeyNotFoundException("Compliance job not found.");

            if (job.JobType is not (ComplianceJobType.Erasure or ComplianceJobType.RetentionSweep))
                throw new InvalidOperationException("Certificates are issued only for Erasure and RetentionSweep jobs.");
            if (job.Status is not (ComplianceJobStatus.Completed or ComplianceJobStatus.PartiallyCompleted))
                throw new InvalidOperationException($"The job has not finished yet (status: {job.Status}).");

            var data = await BuildDataAsync(job, cancellationToken);
            var pdf = ErasureCertificatePdf.Render(data);
            return new ErasureCertificateFile($"Erasure_Certificate_{data.CertificateNumber}.pdf", pdf, data.ContentHash);
        }

        private async Task<ErasureCertificateData> BuildDataAsync(ComplianceJob job, CancellationToken cancellationToken)
        {
            var orgName = await _tenants.GetOrganizationNameAsync(job.OrganizationId) ?? job.OrganizationId.ToString();

            string approvedBy;
            if (job.ApprovedByUserId.HasValue)
            {
                var user = await _users.GetUserByIdAndOrgAsync(job.ApprovedByUserId.Value, job.OrganizationId);
                approvedBy = user == null ? job.ApprovedByUserId.Value.ToString() : $"{user.FullName} ({user.Email})";
            }
            else
            {
                approvedBy = job.ApprovedAtUtc.HasValue
                    ? "Automatically, under an active retention policy (RetentionSweep:AutoApprove)"
                    : "Not recorded";
            }

            var lines = new List<ErasureCertificateSourceLine>();
            foreach (var step in job.Steps.OrderBy(s => s.DataSource?.SourceName ?? s.DataSourceId.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                int? version = null;
                if (step.MappingVersionId.HasValue)
                {
                    var mv = await _mappingVersions.GetByIdAsync(job.OrganizationId, step.MappingVersionId.Value, tracking: false, cancellationToken);
                    version = mv?.VersionNumber;
                }

                lines.Add(new ErasureCertificateSourceLine(
                    step.DataSourceId,
                    step.DataSource?.SourceName ?? step.DataSourceId.ToString(),
                    step.DataSource?.DbType.ToString() ?? "Unknown",
                    version,
                    step.Status.ToString(),
                    step.MatchedRows,
                    step.AffectedRows,
                    step.VerifiedZeroAfter,
                    step.CompletedAtUtc,
                    Outcome(step),
                    step.ErrorSanitized));
            }

            var isComplete = job.Status == ComplianceJobStatus.Completed
                             && job.Steps.All(s => s.Status == ComplianceStepStatus.Completed
                                                   && (s.MatchedRows == 0 || s.VerifiedZeroAfter));

            var statement = isComplete
                ? "Personal data of this data principal was erased in every listed source. In Kavach's own records Kavach anonymised it; in the organisation's systems the system owner did it (Kavach does not change those databases), and a read-only check afterwards found none of the old values."
                : "PARTIAL: personal data was NOT erased in every listed source. See the sources marked 'Not erased' or 'Not verified'.";

            var hash = ComputeHash(job);
            var number = $"KAV-{(job.JobType == ComplianceJobType.Erasure ? "ER" : "RS")}-{job.Id.ToString("N")[..12].ToUpperInvariant()}";

            return new ErasureCertificateData(
                number, orgName, job.Id, job.JobType.ToString(), job.DataPrincipalId, job.SourceRequestId,
                job.CreatedAtUtc, job.ApprovedAtUtc, approvedBy, job.CompletedAtUtc,
                isComplete, statement, lines, hash, DateTime.UtcNow);
        }

        private static string Outcome(ComplianceJobStep step) => step.Status switch
        {
            // Erasure finds nothing to do when the person has no identity key in the source: say that, not "no records".
            ComplianceStepStatus.Completed when step.MatchedRows == 0
                                               && step.ErrorSanitized != null
                                               && (step.ErrorSanitized.Contains("No identity link", StringComparison.OrdinalIgnoreCase)
                                                   || step.ErrorSanitized.Contains("no key in this system", StringComparison.OrdinalIgnoreCase))
                => "No linked record",
            ComplianceStepStatus.Completed when step.ManualTaskDoneAtUtc != null && step.VerifiedZeroAfter => "Erased by the system owner, checked by Kavach",
            ComplianceStepStatus.Completed when step.ManualTaskDoneAtUtc != null => "Confirmed by the system owner (not checked)",
            ComplianceStepStatus.AwaitingAction => "Waiting for the system owner",
            ComplianceStepStatus.Completed when step.MatchedRows == 0 => "No records found",
            ComplianceStepStatus.Completed when step.VerifiedZeroAfter => "Erased and verified",
            ComplianceStepStatus.Completed => "Not verified",
            ComplianceStepStatus.Blocked => "Not erased (blocked)",
            _ => "Not erased"
        };

        /// <summary>SHA-256 over the stored facts only (no names, no generation time), so it never changes.</summary>
        private static string ComputeHash(ComplianceJob job)
        {
            var facts = new
            {
                job.Id,
                job.OrganizationId,
                job.DataPrincipalId,
                job.SourceRequestId,
                JobType = job.JobType.ToString(),
                Status = job.Status.ToString(),
                job.CreatedAtUtc,
                job.ApprovedByUserId,
                job.ApprovedAtUtc,
                job.CompletedAtUtc,
                Steps = job.Steps
                    .OrderBy(s => s.DataSourceId)
                    .Select(s => new
                    {
                        s.DataSourceId,
                        Status = s.Status.ToString(),
                        s.MappingVersionId,
                        s.MatchedRows,
                        s.AffectedRows,
                        s.VerifiedZeroAfter,
                        s.CompletedAtUtc
                    })
            };

            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(facts)));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
