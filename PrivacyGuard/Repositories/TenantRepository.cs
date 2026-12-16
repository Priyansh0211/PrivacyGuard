using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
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

        public async Task<(Organization org, User admin)> CreateTenantWithAdminAsync(Organization org, User admin, List<Role> roles)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                _context.Organizations.Add(org);

                var rolesToAdd = (roles != null && roles.Any())
                    ? roles
                    : (admin.UserRole != null ? new List<Role> { admin.UserRole } : new List<Role>());

                if (rolesToAdd.Any())
                {
                    foreach (var role in rolesToAdd)
                    {
                        role.OrganizationId = org.OrganizationId;
                    }

                    _context.Roles.AddRange(rolesToAdd);

                    var allPermissions = await _context.Permissions.ToListAsync();
                    var rolePermissions = new List<RolePermission>();

                    // DPO aur Staff ke liye default permission sets
                    var dpoPermissionPrefixes = new[]
                    {
                "DPIA.", "Breach.", "Retention.", "Audit.", "Compliance.",
                "Notices.View", "Consent.View", "Grievance.View", "PrivacyRequest.View", "Reports.",
                // Data connectors: approval sirf DPO ka (RoleGuard.DpoOnlyPermissionNames), plus dekhne ki permissions
                "Mapping.Approve", "ComplianceJob.Approve", "ComplianceJob.View", "DataSource.View"
            };

                    var staffPermissionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Notices.View", "Notices.Create", "Notices.Update",
                "Consent.View",
                "Grievance.View", "Grievance.Manage",
                "PrivacyRequest.View", "PrivacyRequest.Manage",
                "DataPrincipal.View", "DataPrincipal.Create",
                "Reports.View"
            };

                    foreach (var role in rolesToAdd)
                    {
                        IEnumerable<Permission> matchedPermissions;

                        if (string.Equals(role.Name, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
                        {
                            // Sab kuch, approval chhod kar: wo sirf DPO ka hai
                            matchedPermissions = allPermissions.Where(p => !RoleGuard.IsDpoOnlyPermission(p.SystemName));
                        }
                        else if (RoleGuard.IsDeputyDpoRole(role.Name))
                        {
                            // DPO ki jagah sirf approve karna, plus wo dekhna jo approve karna hai
                            matchedPermissions = allPermissions.Where(p =>
                                RoleGuard.IsDpoOnlyPermission(p.SystemName)
                                || p.SystemName == "DataSource.View"
                                || p.SystemName == "ComplianceJob.View");
                        }
                        else if (string.Equals(role.Name, "DPO", StringComparison.OrdinalIgnoreCase))
                        {
                            matchedPermissions = allPermissions.Where(p =>
                                dpoPermissionPrefixes.Any(prefix =>
                                    p.SystemName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                        }
                        else
                        {
                            // Staff / default operational role
                            matchedPermissions = allPermissions.Where(p =>
                                staffPermissionNames.Contains(p.SystemName));
                        }

                        rolePermissions.AddRange(matchedPermissions.Select(p => new RolePermission
                        {
                            Id = Guid.NewGuid(),
                            RoleId = role.Id,
                            PermissionId = p.Id
                        }));
                    }

                    if (rolePermissions.Any())
                    {
                        _context.RolePermissions.AddRange(rolePermissions);
                    }
                }

                admin.OrganizationId = org.OrganizationId;
                admin.UserRole = null; // Duplicate tracking se bachne ke liye RoleId already set hai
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

        public async Task<string?> GetOrganizationNameAsync(Guid organizationId)
        {
            return await _context.Organizations
                .AsNoTracking()
                .Where(o => o.OrganizationId == organizationId)
                .Select(o => o.Name)
                .FirstOrDefaultAsync();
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
                .Where(r => r.OrganizationId == organizationId
                            && r.Name != "SuperAdmin"
                            && r.Name != "DataPrincipal")
                .OrderBy(r => r.Name)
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