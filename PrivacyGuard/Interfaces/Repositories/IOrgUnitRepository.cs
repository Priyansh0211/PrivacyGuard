using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IOrgUnitRepository
    {
        Task<OrgUnit> AddAsync(OrgUnit orgUnit);
        Task<OrgUnit?> GetByIdAsync(Guid id, Guid organizationId);
        Task<IEnumerable<OrgUnit>> GetAllByOrgIdAsync(Guid organizationId);
        void Update(OrgUnit orgUnit);
        void Delete(OrgUnit orgUnit);
        Task<int> SaveChangesAsync();

        // Advanced Validations & Counts
        Task<bool> IsUnitCodeUniqueAsync(string unitCode, Guid organizationId, Guid? excludeId = null);
        //Task<int> GetPrincipalsCountAsync(Guid orgUnitId);
        Task<Dictionary<Guid, int>> GetStaffCountsByOrgUnitAsync(Guid organizationId);
        Task<Dictionary<Guid, int>> GetDataPrincipalCountsByOrgUnitAsync(Guid organizationId);
        Task<bool> HasChildrenAsync(Guid orgUnitId);
        Task<bool> HasAssignedUsersAsync(Guid orgUnitId);
        Task<bool> HasAssignedDataPrincipalsAsync(Guid orgUnitId);
        Task<bool> HasActiveStaffAsync(Guid orgUnitId);
        Task<bool> HasActiveChildrenAsync(Guid orgUnitId);

        /// <summary>Id and parent of every unit in the organization (read-only), to walk the tree.</summary>
        Task<List<OrgUnitNode>> GetHierarchyAsync(Guid organizationId);

        /// <summary>True when the unit exists in this organization and is active.</summary>
        Task<bool> ExistsActiveAsync(Guid orgUnitId, Guid organizationId);
    }
}