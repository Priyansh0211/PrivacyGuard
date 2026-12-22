using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Erasure and DSAR for API Bridge sources: Kavach cannot reach their database, so it sends a signed request to
    /// the source system and records the answer (at once, or later through the signed results webhook).
    /// </summary>
    public interface IApiBridgeService
    {
        /// <summary>Runs (or keeps waiting on) one compliance step for an API Bridge source.</summary>
        Task<ApiBridgeStepOutcome> RunStepAsync(ComplianceJob job, ComplianceJobStep step, DataSourceConfig dataSource,
            CancellationToken cancellationToken);

        /// <summary>The source system reports a result (headers X-Provider-Key, X-Kavach-Timestamp, X-Kavach-Signature).</summary>
        Task<WebhookBatchResult> ReceiveResultAsync(string keyId, string timestamp, string signature, byte[] rawBody,
            CancellationToken cancellationToken);

        /// <summary>Creates a new outbound signing secret for the source (the old one stops working). Shown once.</summary>
        Task<ApiBridgeSecretResponse> RotateSecretAsync(Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken);
    }
}
