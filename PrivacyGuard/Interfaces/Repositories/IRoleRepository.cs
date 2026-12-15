using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using static PrivacyGuard.DTOs.RolePermissionDto;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IRoleRepository
    {
        Task<List<PrivacyGuard.DTOs.RoleSummaryDto>> GetRoleSummariesAsync(Guid organizationId);
        Task<List<Permission>> GetAllPermissionsAsync();
        Task<bool> CreateRoleWithPermissionsAsync(Role role, List<RolePermission> rolePermissions); 
        Task<List<Permission>> GetUserPermissionDetailsAsync(Guid userId);
        Task<List<string>> GetUserPermissionsAsync(Guid userId);
        Task<RolePermissionResponseDto?> GetRoleForEditAsync(Guid roleId, Guid organizationId);
        Task<bool> UpdateRoleAndPermissionsAsync(Guid roleId, Guid organizationId, string name, string description, List<int> permissionIds);
        Task<Role?> GetRoleAsync(Guid roleId, Guid organizationId);
        Task<bool> RoleNameExistsAsync(Guid organizationId, string name, Guid? excludeRoleId = null);
        Task<bool> UserBelongsToOrganizationAsync(Guid userId, Guid organizationId);

        /// <summary>True when the role has at least one permission that the user's own role does not have.</summary>
        Task<bool> RoleHasPermissionOutsideUserAsync(Guid roleId, Guid userId);
    }

}
