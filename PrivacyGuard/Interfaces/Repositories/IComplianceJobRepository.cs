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

        // Atomic claim: sirf ek job, UPDLOCK/READPAST ke saath. Expire hua Running lease bhi wapas uthta hai.
        Task<ComplianceJob?> ClaimNextJobAsync(
            string workerId,
            TimeSpan leaseDuration,
            DateTime nowUtc,
            Guid? organizationId = null,
            CancellationToken cancellationToken = default);

        // Lease tabhi badhta hai jab job abhi bhi isi worker ka aur Running ho (cancel hone par false)
        Task<bool> TryExtendLeaseAsync(
            Guid jobId,
            string workerId,
            DateTime newLeaseUntilUtc,
            CancellationToken cancellationToken = default);

        // Attempt ka result tabhi likhta hai jab job abhi bhi isi worker ka aur Running ho
        Task<bool> CompleteAttemptAsync(
            Guid jobId,
            string workerId,
            ComplianceJobStatus newStatus,
            DateTime? nextAttemptAtUtc,
            DateTime? completedAtUtc,
            CancellationToken cancellationToken = default);

        /// <summary>A poll that only waited for an API Bridge source does not use up a retry attempt.</summary>
        Task UndoAttemptCountAsync(Guid jobId, CancellationToken cancellationToken = default);

        /// <summary>Lets the worker pick a queued job up now (an API Bridge result arrived).</summary>
        Task WakeAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default);

        Task<ComplianceJob> CreateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default);

        Task<ComplianceJob> UpdateAsync(
            ComplianceJob entity,
            CancellationToken cancellationToken = default);

        Task<ComplianceJobStep> UpdateStepAsync(
            ComplianceJobStep step,
            CancellationToken cancellationToken = default);

        /// <summary>Forget every tracked entity (the worker calls it after each job attempt).</summary>
        void ClearTracking();

    }
}