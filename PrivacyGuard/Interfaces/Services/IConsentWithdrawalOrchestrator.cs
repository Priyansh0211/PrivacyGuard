using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services;

public interface IConsentWithdrawalOrchestrator
{
    Task<WithdrawalOrchestrationResultDto> OrchestrateWithdrawalAsync(
        Guid consentRecordId,
        Guid organizationId,
        WithdrawConsentRequestDto? request = null,
        Guid? requiredDataPrincipalId = null,
        CancellationToken cancellationToken = default);

    Task<int> ProcessPendingDispatchesAsync(int batchSize = 25, CancellationToken cancellationToken = default);

    Task<(bool IsSuccess, string Message)> RecordProcessorAcknowledgementAsync(
        ProcessorAckRequestDto ack,
        string? incomingSignatureHeader,
        CancellationToken cancellationToken = default);

    Task<WithdrawalAuditEvidenceDto?> GetAuditEvidenceAsync(
        Guid consentRecordId,
        Guid organizationId,
        CancellationToken cancellationToken = default);
}