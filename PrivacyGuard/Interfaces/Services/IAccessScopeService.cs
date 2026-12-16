using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IAccessScopeService
    {
        // null = org-wide (koi restriction nahi), warna allowed unit IDs (apni unit + child units)
        Task<HashSet<Guid>?> GetAllowedUnitIdsAsync(Guid organizationId, string? callerRole, Guid callerUnitId);

        // Role ki saari permissions caller ke paas hain? (SuperAdmin/SystemAdmin ke liye hamesha true)
        Task<bool> CanAssignRoleAsync(Guid callerUserId, string? callerRole, Guid roleId);

        // User ki abhi wali (live) org unit, token purana ho sakta hai. User na mile to null.
        Task<UserOrgUnitInfo?> GetLiveOrgUnitAsync(Guid organizationId, Guid userId);

        // Unit isi organization me hai aur active hai?
        Task<bool> IsActiveUnitInOrganizationAsync(Guid organizationId, Guid orgUnitId);
    }
}