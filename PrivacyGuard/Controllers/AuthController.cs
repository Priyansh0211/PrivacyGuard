using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Org.BouncyCastle.Bcpg;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces;
using PrivacyGuard.Interfaces.Services;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;

namespace PrivacyGuard.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private const string AuthCookieName = "kavach_auth_token";
        private readonly ITenantService _tenantService;
        private readonly IAuditService _auditService;

        public AuthController(ITenantService tenantService, IAuditService auditService)
        {
            _tenantService = tenantService;
            _auditService = auditService;
        }

        [HttpPost("register-tenant")]
        [EnableRateLimiting("AuthBruteForcePolicy")]
        public async Task<IActionResult> Register([FromBody] RegisterTenantDto request)
        {
            var result = await _tenantService.InitiateTenantRegistrationOtpAsync(request);

            if (result.IsSuccess)
            {
                return Ok(new
                {
                    otpRequired = true,
                    message = result.Message
                });
            }

            return BadRequest(new { Error = result.Message });
        }

        [HttpPost("verify-registration-otp")]
        [EnableRateLimiting("AuthBruteForcePolicy")]
        public async Task<IActionResult> VerifyRegistrationOtp([FromBody] VerifyOtpDto request)
        {
            var result = await _tenantService.VerifyTenantRegistrationOtpAsync(request);

            if (!result.IsSuccess)
                return Unauthorized(new { message = result.ErrorMessage });

            return Ok(new
            {
                success = true,
                message = "Registration OTP verified and tenant created.",
                organizationId = result.OrganizationId,
                adminId = result.AdminId
            });
        }

        [HttpPost("login")]
        [EnableRateLimiting("AuthBruteForcePolicy")]
        public async Task<IActionResult> Login([FromBody] LoginDto request)
        {
            var result = await _tenantService.LoginAsync(request, GetClientIpAddress());
            if (!result.IsSuccess)
                return Unauthorized(new { message = result.ErrorMessage });

            SetAuthCookie(result.Token);

            return Ok(new
            {
                success = true,
                message = "Login successful."
            });
        }

        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> GetCurrentSession([FromServices] ApplicationDbContext dbContext)
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var email = User.FindFirstValue(ClaimTypes.Email);
            var role = User.FindFirstValue(ClaimTypes.Role);
            var userType = User.FindFirstValue("UserType");
            var orgIdStr = User.FindFirstValue("OrganizationId");


            
            DateTime? issuedAt = null;
            var iatClaim = User.FindFirstValue(JwtRegisteredClaimNames.Iat) ?? User.FindFirstValue("iat");
            if (long.TryParse(iatClaim, out var iatSeconds))
            {
                issuedAt = DateTimeOffset.FromUnixTimeSeconds(iatSeconds).UtcDateTime;
            }

            DateTime? expiresAt = null;
            var expClaim = User.FindFirstValue("exp");
            if(long.TryParse(expClaim,out var expSeconds))
            {
                expiresAt = DateTimeOffset.FromUnixTimeSeconds(expSeconds).UtcDateTime;
            }

            Guid? liveOrgUnitId = null;
            string? liveOrgUnitName = null;

            if (Guid.TryParse(userIdStr, out var userId) &&
                Guid.TryParse(orgIdStr, out var orgId) &&
                string.Equals(userType, "InternalUser", StringComparison.OrdinalIgnoreCase))
            {
                var userUnit = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.UserId == userId && u.OrganizationId == orgId && u.IsActive)
                    .Select(u => new { u.OrgUnitId, OrgUnitName = u.OrgUnit != null ? u.OrgUnit.Name : null })
                    .FirstOrDefaultAsync();

                liveOrgUnitId = userUnit?.OrgUnitId;
                liveOrgUnitName = userUnit?.OrgUnitName;
            }

            var permissions = User.FindAll("Permission")
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct()
                .ToList();

            return Ok(new
            {
                isAuthenticated = true,
                userId = userIdStr,
                email,
                role,
                userType,
                organizationId = orgIdStr,
                orgUnitId = liveOrgUnitId,
                orgUnitName = liveOrgUnitName,
                expiresAt,
                permissions
            });
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> Logout()
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                !Guid.TryParse(User.FindFirstValue("OrganizationId"), out var organizationId))
            {
                return Unauthorized(new { Error = "Invalid token or user data." });
            }

            var actorEmail = User.FindFirstValue(ClaimTypes.Email) ?? userId.ToString();
            var actorRole = User.FindFirstValue(ClaimTypes.Role) ?? "Unknown";

            await _auditService.RecordAuthenticationEventAsync(
                userId,
                organizationId,
                actorEmail,
                actorRole,
                GetClientIpAddress(),
                "Logout");

            var isHttps = Request.IsHttps ||
                          string.Equals(Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);

            Response.Cookies.Delete(AuthCookieName, new CookieOptions
            {
                HttpOnly = true,
                Secure = isHttps,
                SameSite = isHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/"
            });

            return Ok(new
            {
                IsSuccess = true,
                Message = "Logged out successfully."
            });
        }

        [HttpGet("dropdownRole")]
        [Authorize]
        public async Task<IActionResult> GetRolesForDropdown()
        {
            var orgIdStr = User.FindFirstValue("OrganizationId");
            if (string.IsNullOrEmpty(orgIdStr) || !Guid.TryParse(orgIdStr, out var orgId))
            {
                return Unauthorized(new { message = "Organization ID missing in token." });
            }

            var roles = await _tenantService.GetRolesForDropdownAsync(orgId);

            return Ok(roles);
        }

        private string? GetClientIpAddress()
        {
            var remoteIpAddress = HttpContext.Connection.RemoteIpAddress;
            if (remoteIpAddress?.IsIPv4MappedToIPv6 == true)
            {
                remoteIpAddress = remoteIpAddress.MapToIPv4();
            }

            return remoteIpAddress?.ToString();
        }

        private void SetAuthCookie(string token)
        {
            var isHttps = Request.IsHttps ||
                          string.Equals(Request.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);

            var cookieOptions = new CookieOptions
            {
                HttpOnly = true,
                Secure = isHttps,
                SameSite = isHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddDays(7),
                IsEssential = true,
                Path = "/"
            };

            Response.Cookies.Append(AuthCookieName, token, cookieOptions);
        }

        [HttpPost("forgot-password")]
        [EnableRateLimiting("AuthBruteForcePolicy")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto request)
        {
            var result = await _tenantService.SendForgotPasswordOtpAsync(request);
            if (!result.IsSuccess)
                return BadRequest(new { message = result.Message });

            return Ok(new { otpRequired = true, message = result.Message });
        }

        [HttpPost("reset-password")]
        [EnableRateLimiting("AuthBruteForcePolicy")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto request)
        {
            var result = await _tenantService.ResetPasswordAsync(request, GetClientIpAddress());
            if (!result.IsSuccess)
                return BadRequest(new { message = result.Message });

            return Ok(new { success = true, message = result.Message });
        }
    }
}