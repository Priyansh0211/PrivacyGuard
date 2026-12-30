using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// An API Bridge source reports the result of an erasure or DSAR request Kavach sent it. Signed with the source's
    /// webhook key, same rule as the batch webhook. All checks are in <see cref="IApiBridgeService"/>.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Webhook)]
    public sealed class ApiBridgeWebhookController : ControllerBase
    {
        private const int MaxBodyBytes = 25 * 1024 * 1024;
        private readonly IApiBridgeService _apiBridge;

        public ApiBridgeWebhookController(IApiBridgeService apiBridge)
        {
            _apiBridge = apiBridge;
        }

        [HttpPost("api/v1/webhooks/api-bridge/results")]
        [RequestSizeLimit(MaxBodyBytes)]
        public async Task<IActionResult> Results(CancellationToken ct)
        {
            try
            {
                using var buffer = new MemoryStream();
                await Request.Body.CopyToAsync(buffer, ct);

                var result = await _apiBridge.ReceiveResultAsync(
                    Request.Headers["X-Provider-Key"].ToString(),
                    Request.Headers[WebhookSignature.TimestampHeader].ToString(),
                    Request.Headers[WebhookSignature.SignatureHeader].ToString(),
                    buffer.ToArray(),
                    ct);

                return StatusCode(result.StatusCode, result.Body);
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
