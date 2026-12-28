using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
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
        DateTime? CompletedAtUtc,
        // Direct DB erasure: the owner's confirmation (null until then).
        DateTime? ManualTaskDoneAtUtc = null,
        string? ManualTaskNote = null);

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
        List<ComplianceJobStepResponse> Steps,
        // Jisne job banaya: frontend iske liye Approve button band rakhe
        Guid? RequestedByUserId = null);
}
