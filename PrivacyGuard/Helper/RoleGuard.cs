using System;
using System.Linq;

namespace PrivacyGuard.Helpers
{
    public static class RoleGuard
    {
        private static readonly string[] PrivilegedRoles = { "SuperAdmin", "Admin", "SystemAdmin", "DPO" };
        private static readonly string[] SuperRoles = { "SuperAdmin", "SystemAdmin" };
        private const string DataPrincipalRoleName = "DataPrincipal";
        private const string DpoRoleName = "DPO";

        // DPDP faisle: mapping approve karna, erasure/DSAR job approve karna.
        // Ye aam permissions hain: SuperAdmin/SystemAdmin Roles screen se jis role ko chahe de sakte hain
        // (DPO role ko, ya apne role ko bhi). Naye SuperAdmin/SystemAdmin role ko ye apne aap NAHI milti
        // (default off). Jisne mapping ya job banaya, wo use khud approve nahi kar sakta.
        private static readonly string[] ApprovalPermissions = { "Mapping.Approve", "ComplianceJob.Approve" };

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

        public static bool IsApprovalPermission(string? permissionSystemName) =>
            !string.IsNullOrWhiteSpace(permissionSystemName) &&
            ApprovalPermissions.Any(p => p.Equals(permissionSystemName.Trim(), StringComparison.OrdinalIgnoreCase));

        public static IReadOnlyList<string> ApprovalPermissionNames => ApprovalPermissions;

        // Branch-scoped = har non-admin user. Unit assigned nahi hai to kuch bhi access nahi (deny by default).
        public static bool IsBranchScoped(string? roleName, Guid orgUnitId) =>
            !IsPrivilegedRole(roleName);
    }
}