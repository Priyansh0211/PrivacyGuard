using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IUserRepository
    {
        Task<bool> CheckEmailExistsAsync(string email);
        Task<User> CreateUserAsync(User user);

        Task<List<User>> GetUsersByOrganizationIdAsync(Guid organizationId);
        Task<List<DataPrincipal>> GetDataPrincipalsByOrganizationIdAsync(Guid organizationId);

        Task<User?> GetUserByIdAndOrgAsync(Guid userId, Guid organizationId);
        Task UpdateUserAsync(User user);
        Task<Role?> GetRoleInOrganizationAsync(Guid roleId, Guid organizationId);
        Task<OrgUnit?> GetActiveOrgUnitInOrganizationAsync(Guid orgUnitId, Guid organizationId);

        /// <summary>Org unit of an active user in the organization; null when the user is not found.</summary>
        Task<UserOrgUnitInfo?> GetLiveOrgUnitAsync(Guid userId, Guid organizationId);

        /// <summary>Active people of the organization whose role holds the permission (read-only).</summary>
        Task<List<User>> GetUsersWithPermissionAsync(
            Guid organizationId, string permissionSystemName, CancellationToken cancellationToken = default);

        /// <summary>Full names of the given users of the organization, keyed by user id.</summary>
        Task<Dictionary<Guid, string>> GetUserNamesAsync(
            Guid organizationId, IEnumerable<Guid> userIds, CancellationToken cancellationToken = default);
    }
}
