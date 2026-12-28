using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class UserRepository : IUserRepository
    {
        private readonly ApplicationDbContext _context;

        public UserRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<bool> CheckEmailExistsAsync(string email)
        { 
            return await _context.Users.AnyAsync(u => u.Email == email);
        }

        // Sign-in looks up staff first, then data principals by email (any organisation), so a staff
        // account must not reuse the email of a person who can sign in as a data principal.
        public async Task<bool> DataPrincipalEmailExistsAsync(string email)
        {
            return await _context.DataPrincipals
                .AsNoTracking()
                .AnyAsync(dp => dp.Email == email && dp.AnonymizedAt == null);
        }

        public async Task<User> CreateUserAsync(User user)
        {
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            return user;
        }
        public async Task<List<User>> GetUsersByOrganizationIdAsync(Guid organizationId)
        {
            return await _context.Users
                 .AsNoTracking()
                 .Include(u => u.UserRole)
                 .Include(u => u.OrgUnit)
                 // Role-less staff bhi dikhne chahiye; sirf legacy DataPrincipal-role wale hide
                 .Where(u => u.OrganizationId == organizationId
                             && (u.UserRole == null || u.UserRole.Name != "DataPrincipal"))
                 .ToListAsync();
        }
        public async Task<User?> GetUserByIdAndOrgAsync(Guid userId, Guid organizationId)
        {
            return await _context.Users
                .Include(u => u.UserRole)
                .FirstOrDefaultAsync(u => u.UserId == userId && u.OrganizationId == organizationId);
        }
        public async Task<Role?> GetRoleInOrganizationAsync(Guid roleId, Guid organizationId)
        {
            return await _context.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == roleId && r.OrganizationId == organizationId);
        }
        public async Task UpdateUserAsync(User user)
        {
            _context.Users.Update(user);
            await _context.SaveChangesAsync();
        }
        public async Task<OrgUnit?> GetActiveOrgUnitInOrganizationAsync(Guid orgUnitId, Guid organizationId)
        {
            return await _context.OrgUnits
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == orgUnitId && o.OrganizationId == organizationId && o.IsActive);
        }

        public async Task<UserOrgUnitInfo?> GetLiveOrgUnitAsync(Guid userId, Guid organizationId)
        {
            return await _context.Users
                .AsNoTracking()
                .Where(u => u.UserId == userId && u.OrganizationId == organizationId && u.IsActive)
                .Select(u => new UserOrgUnitInfo(u.OrgUnitId, u.OrgUnit != null ? u.OrgUnit.Name : null))
                .FirstOrDefaultAsync();
        }

        public async Task<List<User>> GetUsersWithPermissionAsync(
            Guid organizationId, string permissionSystemName, CancellationToken cancellationToken = default)
        {
            return await _context.Users
                .AsNoTracking()
                .Where(u => u.OrganizationId == organizationId
                            && u.IsActive
                            && u.RoleId != null
                            && _context.RolePermissions.Any(rp => rp.RoleId == u.RoleId
                                && _context.Permissions.Any(p => p.Id == rp.PermissionId
                                                                 && p.SystemName == permissionSystemName)))
                .ToListAsync(cancellationToken);
        }

        public async Task<Dictionary<Guid, string>> GetUserNamesAsync(
            Guid organizationId, IEnumerable<Guid> userIds, CancellationToken cancellationToken = default)
        {
            var ids = userIds.Distinct().ToList();
            return await _context.Users
                .AsNoTracking()
                .Where(u => u.OrganizationId == organizationId && ids.Contains(u.UserId))
                .ToDictionaryAsync(u => u.UserId, u => u.FullName, cancellationToken);
        }
    }
}