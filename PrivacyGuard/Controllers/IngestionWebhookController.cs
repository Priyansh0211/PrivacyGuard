using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Services;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// Webhook channel: signed batches pushed by an external system. The answer 202 is only sent after the rows are
    /// durably staged on disk. All checks are in <see cref="IIngestionWebhookService"/>.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Webhook)]
    public sealed class IngestionWebhookController : ControllerBase
    {
        private readonly IIngestionWebhookService _webhook;

        public IngestionWebhookController(IIngestionWebhookService webhook)
        {
            _webhook = webhook;
        }

        [HttpPost("api/v1/webhooks/data-principals/batch")]
        [HttpPost("api/v1/webhooks/dataprincipals")]
        [RequestSizeLimit(IngestionWebhookService.MaxBodyBytes)]
        public async Task<IActionResult> Batch(CancellationToken ct)
        {
            try
            {
                // The signature is checked on the raw bytes, before anything is parsed.
                using var buffer = new MemoryStream();
                await Request.Body.CopyToAsync(buffer, ct);

                var result = await _webhook.ReceiveBatchAsync(
                    Request.Headers["X-Provider-Key"].ToString(),
                    Request.Headers["X-Kavach-Timestamp"].ToString(),
                    Request.Headers["X-Kavach-Signature"].ToString(),
                    Request.Headers.ContentEncoding.ToString(),
                    buffer.ToArray(),
                    ct);

                if (result.RetryAfterSeconds.HasValue)
                    Response.Headers["Retry-After"] = result.RetryAfterSeconds.Value.ToString();
                return StatusCode(result.StatusCode, result.Body);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
