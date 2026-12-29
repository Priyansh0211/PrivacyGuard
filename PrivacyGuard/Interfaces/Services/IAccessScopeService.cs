using System.Security.Claims;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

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

        // Branch scope of the signed-in staff member, from the role in the token and the unit saved now in the
        // database (a moved user loses the old branch at once). Admin/DPO: whole organisation.
        Task<BranchScope> GetBranchScopeAsync(ClaimsPrincipal user);
        Task<BranchScope> GetBranchScopeAsync(Guid organizationId, Guid userId, string? callerRole);

        // May this scope open the record? True when the record is in the scope, the scope is the whole
        // organisation, or the record does not exist (the caller then answers "not found" as before).
        Task<bool> CanSeeAsync(Guid organizationId, BranchScope scope, ScopedRecordKind kind, Guid id,
            CancellationToken cancellationToken = default);
    }
}