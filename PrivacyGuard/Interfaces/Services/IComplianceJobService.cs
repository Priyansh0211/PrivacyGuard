using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public record CreateComplianceJobRequest(
        Guid? DataPrincipalId,
        Guid? SourceRequestId,
        ComplianceJobType JobType,
        string IdempotencyKey,
        string? CorrelationId,
        IReadOnlyList<Guid>? TargetDataSourceIds);

    public record ComplianceJobStepResponse(
        Guid Id,
        Guid DataSourceId,
        string? DataSourceName,
        ComplianceStepStatus Status,
        int EstimatedRows,
        int MatchedRows,
        int AffectedRows,
        bool VerifiedZeroAfter,
        string? ErrorSanitized,
        int RetryCount,
        DateTime? LastAttemptAtUtc,
        DateTime? CompletedAtUtc);

    public record ComplianceJobResponse(
        Guid Id,
        Guid OrganizationId,
        Guid? DataPrincipalId,
        Guid? SourceRequestId,
        ComplianceJobType JobType,
        ComplianceJobStatus Status,
        string? DryRunSummaryJson,
        Guid? ApprovedByUserId,
        DateTime? ApprovedAtUtc,
        string? CorrelationId,
        string IdempotencyKey,
        DateTime CreatedAtUtc,
        DateTime? CompletedAtUtc,
        List<ComplianceJobStepResponse> Steps);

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