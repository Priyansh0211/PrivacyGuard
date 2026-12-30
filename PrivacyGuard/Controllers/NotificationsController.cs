using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Controllers
{
    /// <summary>
    /// The signed-in person's own in-app alerts (for example a mapping version that waits for their approval).
    /// No permission is needed: everybody sees only their own notifications.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class NotificationsController : ControllerBase
    {
        private readonly INotificationService _service;

        public NotificationsController(INotificationService service)
        {
            _service = service;
        }

        private bool TryGetContext(out Guid organizationId, out Guid userId)
        {
            organizationId = Guid.Empty;
            userId = Guid.Empty;
            return Guid.TryParse(User.FindFirst("OrganizationId")?.Value, out organizationId)
                   && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
        }

        private IActionResult MissingClaims() =>
            BadRequest(new { message = "OrganizationId and UserId claims are required in the token." });

        /// <summary>My notifications, newest first. take is 1 to 100 (default 30).</summary>
        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] bool unreadOnly = false, [FromQuery] int take = 30, CancellationToken ct = default)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return MissingClaims();
                return Ok(await _service.ListAsync(orgId, userId, unreadOnly, take, ct));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        /// <summary>For the bell icon.</summary>
        [HttpGet("unread-count")]
        public async Task<IActionResult> UnreadCount(CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return MissingClaims();
                return Ok(new UnreadCountResponse(await _service.CountUnreadAsync(orgId, userId, ct)));
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("{id:guid}/read")]
        public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return MissingClaims();
                return await _service.MarkReadAsync(orgId, userId, id, ct) ? NoContent() : NotFound();
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }

        [HttpPost("read-all")]
        public async Task<IActionResult> MarkAllRead(CancellationToken ct)
        {
            try
            {
                if (!TryGetContext(out var orgId, out var userId)) return MissingClaims();
                return Ok(new { marked = await _service.MarkAllReadAsync(orgId, userId, ct) });
            }
            catch (Exception ex)
            {
                return this.HandleException(ex);
            }
        }
    }
}
