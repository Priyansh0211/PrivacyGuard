using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class StaffRepository : IStaffRepository
    {
        private readonly ApplicationDbContext _context;

        public StaffRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<bool> StaffExistsAsync(string email)
        {
            // Also a data principal's email: sign-in finds staff first, so that person could not sign in.
            return await _context.Users.AnyAsync(u => u.Email == email)
                || await _context.DataPrincipals.AnyAsync(dp => dp.Email == email && dp.AnonymizedAt == null);
        }

        public async Task<User> AddStaffAsync(User user)
        {
            await _context.Users.AddAsync(user);
            return user;
        }

        public async Task<int> SaveChangesAsync()
        {
            return await _context.SaveChangesAsync();
        }
        public async Task<List<User>> GetStaffByOrganizationIdAsync(Guid organizationId)
        {
            return await _context.Users
                 .AsNoTracking()
                 .Include(u => u.OrgUnit)  
                 .Include(u => u.UserRole) 
                 .Where(u => u.OrganizationId == organizationId
                             // 1. Legacy "DataPrincipal" role wale users exclude karo
                             && (u.UserRole == null || u.UserRole.Name != "DataPrincipal")
                             // 2. Jo customers DataPrincipals table mein hain (chahe RoleId null / 'Unassigned' ho), unhe exclude karo
                             && !_context.DataPrincipals.Any(dp =>
                                 dp.OrganizationId == organizationId &&
                                 (dp.DataPrincipalId == u.UserId ||
                                  (!string.IsNullOrEmpty(dp.Email) && dp.Email.ToLower() == u.Email.ToLower()))))
                 .OrderBy(u => u.FullName)
                 .ToListAsync();
        }
        public async Task<Role?> GetRoleInOrganizationAsync(Guid roleId, Guid organizationId)
        {
            return await _context.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == roleId && r.OrganizationId == organizationId);
        }

        public async Task<OrgUnit?> GetActiveOrgUnitInOrganizationAsync(Guid orgUnitId, Guid organizationId)
        {
            return await _context.OrgUnits
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == orgUnitId && o.OrganizationId == organizationId && o.IsActive);
        }
    }
}