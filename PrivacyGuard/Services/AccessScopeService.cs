using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    public class AccessScopeService : IAccessScopeService
    {
        private readonly IOrgUnitRepository _orgUnits;
        private readonly IUserRepository _users;
        private readonly IRoleRepository _roles;

        public AccessScopeService(IOrgUnitRepository orgUnits, IUserRepository users, IRoleRepository roles)
        {
            _orgUnits = orgUnits;
            _users = users;
            _roles = roles;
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
    }
}