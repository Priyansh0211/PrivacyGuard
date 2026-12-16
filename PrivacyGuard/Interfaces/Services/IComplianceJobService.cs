using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IComplianceJobService
    {
        Task<ComplianceJobResponse> CreateAndDryRunAsync(
            Guid organizationId,
            CreateComplianceJobRequest request,
            CancellationToken cancellationToken = default);

        Task<ComplianceJobResponse?> ApproveAndQueueAsync(
            Guid jobId,
            Guid organizationId,
            Guid approvedByUserId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Step 10: queues a job approved by an active retention policy instead of a person
        /// (only when RetentionSweep:AutoApprove is on). ApprovedByUserId stays empty; the certificate says so.
        /// </summary>
        Task<ComplianceJobResponse?> ApproveByRetentionPolicyAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ComplianceJobResponse?> CancelAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ComplianceJobResponse?> GetByIdAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<List<ComplianceJobResponse>> GetByOrganizationAsync(
            Guid organizationId,
            ComplianceJobStatus? status = null,
            CancellationToken cancellationToken = default);

        Task<int> ProcessDueJobsAsync(
            string workerId,
            int batchSize = 10,
            CancellationToken cancellationToken = default, Guid? organizationId = null);

        Task<ComplianceJobResponse?> RetryAsync(
            Guid jobId,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}