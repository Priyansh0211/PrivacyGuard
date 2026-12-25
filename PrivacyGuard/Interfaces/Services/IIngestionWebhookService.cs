using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IIngestionWebhookService
    {
        /// <summary>
        /// Handles one signed batch (headers X-Provider-Key, X-Kavach-Timestamp, X-Kavach-Signature).
        /// The result holds the HTTP status and body for the controller to send.
        /// </summary>
        Task<WebhookBatchResult> ReceiveBatchAsync(string keyId, string timestamp, string signature, string contentEncoding,
            byte[] rawBody, CancellationToken cancellationToken);
    }
}
