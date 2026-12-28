using System.Security.Claims;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class AccessScopeService : IAccessScopeService
    {
        private readonly IOrgUnitRepository _orgUnits;
        private readonly IUserRepository _users;
        private readonly IRoleRepository _roles;
        private readonly IBranchScopeRepository _records;

        public AccessScopeService(IOrgUnitRepository orgUnits, IUserRepository users, IRoleRepository roles,
            IBranchScopeRepository records)
        {
            _orgUnits = orgUnits;
            _users = users;
            _roles = roles;
            _records = records;
        }
        public async Task<HashSet<Guid>?> GetAllowedUnitIdsAsync(Guid organizationId, string? callerRole, Guid callerUnitId)
        {
            if (!RoleGuard.IsBranchScoped(callerRole, callerUnitId))
                return null; // org-wide

            var units = await _orgUnits.GetHierarchyAsync(organizationId);

            var result = new HashSet<Guid>();

            // Caller ki unit isi org me nahi mili to kuch bhi allowed nahi
            if (!units.Any(u => u.Id == callerUnitId))
                return result;

            var childrenMap = units
                .Where(u => u.ParentId.HasValue)
                .GroupBy(u => u.ParentId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

            var stack = new Stack<Guid>();
            stack.Push(callerUnitId);

            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!result.Add(id)) continue; // cycle guard

                if (childrenMap.TryGetValue(id, out var kids))
                {
                    foreach (var kid in kids) stack.Push(kid);
                }
            }

            return result;
        }
        public async Task<bool> CanAssignRoleAsync(Guid callerUserId, string? callerRole, Guid roleId)
        {
            if (RoleGuard.IsSuperRole(callerRole))
                return true;

            // Role me aisi koi permission nahi honi chahiye jo caller ke paas nahi hai
            return !await _roles.RoleHasPermissionOutsideUserAsync(roleId, callerUserId);
        }

        public Task<UserOrgUnitInfo?> GetLiveOrgUnitAsync(Guid organizationId, Guid userId) =>
            _users.GetLiveOrgUnitAsync(userId, organizationId);

        public Task<bool> IsActiveUnitInOrganizationAsync(Guid organizationId, Guid orgUnitId) =>
            _orgUnits.ExistsActiveAsync(orgUnitId, organizationId);

        public Task<BranchScope> GetBranchScopeAsync(ClaimsPrincipal user)
        {
            Guid.TryParse(user.FindFirst("OrganizationId")?.Value, out var organizationId);
            Guid.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId);
            return GetBranchScopeAsync(organizationId, userId, user.FindFirst(ClaimTypes.Role)?.Value);
        }

        public async Task<BranchScope> GetBranchScopeAsync(Guid organizationId, Guid userId, string? callerRole)
        {
            if (!RoleGuard.IsBranchScoped(callerRole, Guid.Empty))
                return BranchScope.WholeOrganization;

            // No organisation or user in the token, or the user is gone or inactive: no branch, so nothing is shown.
            if (organizationId == Guid.Empty || userId == Guid.Empty)
                return new BranchScope(Array.Empty<Guid>());

            var unitId = (await _users.GetLiveOrgUnitAsync(userId, organizationId))?.OrgUnitId;
            var allowed = await GetAllowedUnitIdsAsync(organizationId, callerRole, unitId ?? Guid.Empty);
            return allowed == null ? BranchScope.WholeOrganization : new BranchScope(allowed);
        }

        public async Task<bool> CanSeeAsync(Guid organizationId, BranchScope scope, ScopedRecordKind kind, Guid id,
            CancellationToken cancellationToken = default)
        {
            if (scope.IsWholeOrganization) return true;
            var (found, unitId) = await _records.GetRecordUnitAsync(organizationId, kind, id, cancellationToken);
            return !found || scope.Allows(unitId);
        }
    }
}