using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IComplianceJobRepository
    {
        Task<ComplianceJob?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ComplianceJob?> GetByIdempotencyKeyAsync(
            string idempotencyKey,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<List<ComplianceJob>> GetByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status = null,
            CancellationToken cancellationToken = default);

        Task<List<ComplianceJob>> ClaimDueJobsAsync(
            string workerId,
            int batchSize,
            TimeSpan leaseDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);

        Task<ComplianceJob> CreateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default);

        Task<ComplianceJob> UpdateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default);

        Task<ComplianceJobStep> UpdateStepAsync(
            ComplianceJobStep step,
            CancellationToken cancellationToken = default);
    }
}