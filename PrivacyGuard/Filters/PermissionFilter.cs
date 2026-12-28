using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PrivacyGuard.Interfaces.Services;
using System;
using System.Linq;
using System.Security.Claims;

namespace PrivacyGuard.Filters
{
    public class PermissionFilter : IAsyncAuthorizationFilter
    {
        private readonly string _permission;
        private readonly IRoleService _roleService;

        public PermissionFilter(string permission, IRoleService roleService)
        {
            _permission = permission;
            _roleService = roleService;
        }

        // Approval is a DPO permission that is off by default for admins (Step 1), so it gets its own hint.
        private static string DeniedMessage(string permission) =>
            permission is "Mapping.Approve" or "ComplianceJob.Approve" or "DPIA.Approve"
                ? "Your role does not have the approval permission. Ask an administrator to turn it on for your role in Roles & permissions, then sign out and sign in again."
                : $"Your role does not have the \"{permission}\" permission needed for this. Ask an administrator to add it in Roles & permissions.";

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            // Permissions are already issued in the JWT at login time. This is
            // important for DataPrincipals because NameIdentifier is their
            // DataPrincipalId, not a Users.UserId.
            var tokenPermissions = context.HttpContext.User
                .FindAll("Permission")
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (tokenPermissions.Contains(_permission))
                return;

            // Backward-compatible fallback for older internal-user tokens.
            var userIdClaim = context.HttpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (string.IsNullOrEmpty(userIdClaim))
            {
                context.Result = new UnauthorizedResult(); // 401 Unauthorized
                return;
            }

            var userId = Guid.Parse(userIdClaim);

            // 2. हमारी पुरानी Service से यूज़र की सारी Permissions लाना
            var userPermissions = await _roleService.GetUserPermissionsAsync(userId);

            // 3. चेक करना कि क्या इस यूज़र की लिस्ट में मांगी गई Permission है?
            if (userPermissions == null || !userPermissions.Contains(_permission))
            {
                // 403 with the missing permission, so every screen can say exactly what to ask for.
                context.Result = new ObjectResult(new { message = DeniedMessage(_permission), permission = _permission })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
                return;
            }
        }
    }
}