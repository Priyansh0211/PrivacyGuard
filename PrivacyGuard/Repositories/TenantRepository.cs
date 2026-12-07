using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;
using System.Data;

namespace PrivacyGuard.Repositories
{
    public class TenantRepository : ITenantRepository
    {
        private readonly ApplicationDbContext _context;

        public TenantRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<(Organization org, User admin)> CreateTenantWithAdminAsync(Organization org, User admin)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                
                _context.Organizations.Add(org);

               
                if (admin.UserRole != null)
                {
                    _context.Roles.Add(admin.UserRole);

                   
                    var allPermissions = await _context.Permissions.ToListAsync();

                   
                    var rolePermissions = allPermissions.Select(p => new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = admin.UserRole.Id,
                        PermissionId = p.Id
                    }).ToList();

                    _context.RolePermissions.AddRange(rolePermissions);
                }

                admin.OrganizationId = org.OrganizationId;
                _context.Users.Add(admin);

                
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return (org, admin);
            }
            catch (Exception)
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

      

        public async Task<User?> GetUserByEmailAsync(string email)
        {
            return await _context.Users
                .Include(u => u.UserRole)
                .Include(u => u.Organization)
                .FirstOrDefaultAsync(u => u.Email == email);
        }

        public async Task<DataPrincipal?> GetDataPrincipalByEmailAsync(string email)
        {
            return await _context.DataPrincipals
                .Include(dp => dp.Role)
                .Include(dp => dp.Organization)
                .FirstOrDefaultAsync(dp => dp.Email == email && dp.IsActive);
        }

        public async Task<bool> IsOrganizationActiveAsync(Guid organizationId)
        {
            return await _context.Organizations.AnyAsync(o => o.OrganizationId == organizationId && o.IsActive);
        }
        public async Task UpdateUserAsync(User user)
        {
            await _context.SaveChangesAsync();
        }

        public async Task UpdateDataPrincipalAsync(DataPrincipal dataPrincipal)
        {
            await _context.SaveChangesAsync();
        }
        public async Task<List<string>> GetPermissionsByRoleIdAsync(Guid? roleId)
        {
            if (roleId == null || roleId == Guid.Empty)
            {
                return new List<string>();
            }

            return await _context.RolePermissions
                .Include(rp => rp.Permission)
                .Where(rp => rp.RoleId == roleId && rp.Permission != null)
                .Select(rp => rp.Permission!.SystemName)
                .ToListAsync();
        }
        
        public async Task<List<RoleDropdownDto>> GetRolesForDropdownAsync(Guid organizationId)
        {
            return await _context.Roles
                .Where(r => r.OrganizationId == organizationId)
                .Select(r => new RoleDropdownDto
                {
                    Id = r.Id,
                    Name = r.Name
                })
                .ToListAsync();
        }

        public async Task<User> getCheck(string AdminEmail, string OrganizationName)
        {
            var result = await _context.Users.Where(e => (e.Email == AdminEmail) && (e.Organization.Name == OrganizationName)).FirstOrDefaultAsync();
            return result;
        }
    }
}