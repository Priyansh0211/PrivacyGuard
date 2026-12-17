using System;
using System.Linq;

namespace PrivacyGuard.Helpers
{
    public static class RoleGuard
    {
        private static readonly string[] PrivilegedRoles = { "SuperAdmin", "Admin", "SystemAdmin", "DPO", "DeputyDPO" };
        private static readonly string[] SuperRoles = { "SuperAdmin", "SystemAdmin" };
        private const string DataPrincipalRoleName = "DataPrincipal";
        private const string DpoRoleName = "DPO";

        // DPO chhutti par ho to SuperAdmin kisi bharose ke insaan ko ye role deta hai (wapas lena bhi SuperAdmin ka kaam).
        private const string DeputyDpoRoleName = "DeputyDPO";

        // DPDP faisle (mapping approve karna, erasure/DSAR job approve karna, DSAR export download)
        // sirf approver roles (DPO, DeputyDPO) de sakte hain. Ye permissions kisi aur role ko nahi milti.
        private static readonly string[] DpoOnlyPermissions = { "Mapping.Approve", "ComplianceJob.Approve" };

        // Admin level roles (inhe assign/edit/deactivate karna restricted hai)
        public static bool IsPrivilegedRole(string? roleName) =>
            !string.IsNullOrWhiteSpace(roleName) &&
            PrivilegedRoles.Any(r => r.Equals(roleName.Trim(), StringComparison.OrdinalIgnoreCase));

        // Sirf ye roles privileged roles assign/edit kar sakte hain
        public static bool IsSuperRole(string? roleName) =>
            !string.IsNullOrWhiteSpace(roleName) &&
            SuperRoles.Any(r => r.Equals(roleName.Trim(), StringComparison.OrdinalIgnoreCase));

        // System role jo kisi ke liye create/rename nahi ho sakta
        public static bool IsDataPrincipalRole(string? roleName) =>
            string.Equals(roleName?.Trim(), DataPrincipalRoleName, StringComparison.OrdinalIgnoreCase);

        public static bool IsDpoRole(string? roleName) =>
            string.Equals(roleName?.Trim(), DpoRoleName, StringComparison.OrdinalIgnoreCase);

        public static string DpoRole => DpoRoleName;

        public static bool IsDeputyDpoRole(string? roleName) =>
            string.Equals(roleName?.Trim(), DeputyDpoRoleName, StringComparison.OrdinalIgnoreCase);

        public static string DeputyDpoRole => DeputyDpoRoleName;

        // Approval sirf in do roles ke paas
        public static bool IsApproverRole(string? roleName) => IsDpoRole(roleName) || IsDeputyDpoRole(roleName);

        public static string ApproverRolesText => $"{DpoRoleName} or {DeputyDpoRoleName}";

        public static bool IsDpoOnlyPermission(string? permissionSystemName) =>
            !string.IsNullOrWhiteSpace(permissionSystemName) &&
            DpoOnlyPermissions.Any(p => p.Equals(permissionSystemName.Trim(), StringComparison.OrdinalIgnoreCase));

        public static IReadOnlyList<string> DpoOnlyPermissionNames => DpoOnlyPermissions;

        // Branch-scoped = har non-admin user. Unit assigned nahi hai to kuch bhi access nahi (deny by default).
        public static bool IsBranchScoped(string? roleName, Guid orgUnitId) =>
            !IsPrivilegedRole(roleName);
    }
}