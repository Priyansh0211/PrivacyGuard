using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IComplianceJobRepository
    {
        Task<ComplianceJob?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        // Jobs started from one privacy request (no steps), newest first.
        Task<List<ComplianceJob>> GetBySourceRequestAsync(
            Guid sourceRequestId,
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

        // One page, newest first. search: a job id / person id, or text in the person's reference or name.
        Task<(List<ComplianceJob> Rows, int TotalCount)> GetPageByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status,
            string? search,
            int page,
            int pageSize,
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

        // ---- Erasure tasks (Direct DB steps waiting for the system owner)

        /// <summary>One step with its job and data source, tracked so it can be updated.</summary>
        Task<ComplianceJobStep?> GetStepWithJobAsync(Guid stepId, Guid organizationId, CancellationToken cancellationToken = default);

        Task<(List<ErasureTaskListItem> Rows, int TotalCount)> GetErasureTasksPageAsync(
            Guid organizationId, bool openOnly, int page, int pageSize, CancellationToken cancellationToken = default, Guid? stepId = null);

        Task<int> CountOpenErasureTasksAsync(Guid organizationId, CancellationToken cancellationToken = default);

        /// <summary>A job waiting for owners goes back to the queue, so the worker finishes it (status, request, certificate).</summary>
        Task RequeueAfterManualTaskAsync(Guid jobId, Guid organizationId, CancellationToken cancellationToken = default);

        Task<ComplianceJobStep> UpdateStepAsync(
            ComplianceJobStep step,
            CancellationToken cancellationToken = default);

        /// <summary>Forget every tracked entity (the worker calls it after each job attempt).</summary>
        void ClearTracking();

    }
}