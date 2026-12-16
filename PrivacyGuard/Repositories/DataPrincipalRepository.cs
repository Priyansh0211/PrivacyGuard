using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore; // .Include() ke liye ye bahut zaroori hai
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class DataPrincipalRepository : IDataPrincipalRepository
    {
        private readonly ApplicationDbContext _context;

        public DataPrincipalRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<DataPrincipal> AddDataPrincipalAsync(DataPrincipal dataPrincipal)
        {
            await _context.DataPrincipals.AddAsync(dataPrincipal);
            return dataPrincipal;
        }

        public async Task SaveChangesAsync()
        {
            await _context.SaveChangesAsync();
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<bool> ExistsAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .AsNoTracking()
                .AnyAsync(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId, cancellationToken);
        }

        public async Task<DataPrincipal?> GetForUpdateAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .FirstOrDefaultAsync(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<DataPrincipal?> GetForUpdateWithIdentifiersAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .Include(p => p.Identifiers)
                .FirstOrDefaultAsync(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<bool> IsAnonymizedAsync(Guid dataPrincipalId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .AsNoTracking()
                .AnyAsync(p => p.DataPrincipalId == dataPrincipalId
                               && p.AnonymizedAt != null
                               && p.PasswordHash == null
                               && !p.IsActive,
                    cancellationToken);
        }

        public async Task<List<PrincipalRef>> GetAnonymizedNeedingExternalSweepAsync(
            Guid? organizationId, int take, CancellationToken cancellationToken = default)
        {
            var query = _context.DataPrincipals
                .AsNoTracking()
                .Where(dp => dp.AnonymizedAt != null
                             && _context.PrincipalIdentityMaps.Any(m => m.DataPrincipalId == dp.DataPrincipalId
                                                                       && m.OrganizationId == dp.OrganizationId)
                             && !_context.ComplianceJobs.Any(j => j.DataPrincipalId == dp.DataPrincipalId
                                                                  && j.OrganizationId == dp.OrganizationId
                                                                  && (j.JobType == ComplianceJobType.Erasure
                                                                      || j.JobType == ComplianceJobType.RetentionSweep)
                                                                  // created after the anonymization, or an erasure job
                                                                  // that itself anonymized the person and finished after it
                                                                  && (j.CreatedAtUtc >= dp.AnonymizedAt
                                                                      || j.CompletedAtUtc >= dp.AnonymizedAt)));

            if (organizationId.HasValue)
                query = query.Where(dp => dp.OrganizationId == organizationId.Value);

            return await query
                .OrderBy(dp => dp.AnonymizedAt)
                .Take(take)
                .Select(dp => new PrincipalRef(dp.OrganizationId, dp.DataPrincipalId))
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> IsFlaggedOnLegalHoldAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .AsNoTracking()
                .Where(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId)
                .Select(p => p.IsOnLegalHold)
                .FirstOrDefaultAsync(cancellationToken);
        }

        // ==========================================
        // NAYA METHOD: EF Core Query for 360-View
        // ==========================================
        public async Task<DataPrincipal?> GetWithIdentifiersAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.DataPrincipals
                .AsNoTracking()
                .Include(dp => dp.Identifiers)
                .FirstOrDefaultAsync(dp => dp.DataPrincipalId == dataPrincipalId && dp.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<DataPrincipal?> Get360ViewEntityAsync(Guid dataPrincipalId, Guid organizationId)
        {
            // Ek hi query mein DataPrincipal ke sath uski saari related lists aur nested tables fetch kar li
            return await _context.DataPrincipals
                .Include(dp => dp.Role)
                .Include(dp => dp.Identifiers)
                .Include(dp => dp.PrivacyRequests)
                .Include(dp => dp.ConsentRecords)
                    .ThenInclude(cr => cr.ConsentDetails)
                        .ThenInclude(cd => cd.ConsentPurpose) // Ye include real purpose name laane ke liye zaroori hai
                .FirstOrDefaultAsync(dp => dp.DataPrincipalId == dataPrincipalId
                                        && dp.OrganizationId == organizationId);
        }
        public async Task<(List<DataPrincipal> Principals, int TotalCount)> GetPaginatedDataPrincipalsAsync(
        Guid organizationId, string search, string classType, int page, int pageSize, HashSet<Guid>? allowedUnitIds = null)
        {
            var query = _context.DataPrincipals.AsQueryable()
                                .Where(dp => dp.OrganizationId == organizationId && dp.AnonymizedAt == null);

            if (allowedUnitIds != null)
            {
                var allowed = allowedUnitIds.ToList();
                query = query.Where(dp => dp.OrgUnitId.HasValue && allowed.Contains(dp.OrgUnitId.Value));
            }
            // Filters apply karna
            if (!string.IsNullOrEmpty(classType))
            {
                query = query.Where(dp => dp.Class.ToLower() == classType.ToLower());
            }

            if (!string.IsNullOrEmpty(search))
            {
                search = search.ToLower();
                query = query.Where(dp =>
                    (dp.FullName != null && dp.FullName.ToLower().Contains(search)) ||
                    (dp.Email != null && dp.Email.ToLower().Contains(search)) ||
                    (dp.Mobile != null && dp.Mobile.Contains(search)) ||
                    dp.ReferenceId.ToLower().Contains(search)
                );
            }

            int totalCount = await query.CountAsync();

            var principals = await query
                .OrderByDescending(dp => dp.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return (principals, totalCount);
        }
        // ==========================================
        // FAST DASHBOARD COUNT (Optimized for Millions of rows)
        // ==========================================
        public async Task<int> GetTotalPrincipalsCountAsync(Guid organizationId, Guid? orgUnitId = null, HashSet<Guid>? allowedUnitIds = null)
        {
            var query = _context.DataPrincipals.Where(dp => dp.OrganizationId == organizationId && dp.AnonymizedAt == null);

            // Branch scoping
            if (allowedUnitIds != null)
            {
                var allowed = allowedUnitIds.ToList();
                query = query.Where(dp => dp.OrgUnitId.HasValue && allowed.Contains(dp.OrgUnitId.Value));
            }

            // Specific unit ka filter (optional)
            if (orgUnitId.HasValue)
            {
                query = query.Where(dp => dp.OrgUnitId == orgUnitId.Value);
            }

            return await query.CountAsync();
        }
        public async Task<Guid?> GetDataPrincipalRoleIdAsync(Guid organizationId)
        {
            return await _context.Roles
                .Where(r => r.OrganizationId == organizationId && r.Name == "DataPrincipal")
                .Select(r => (Guid?)r.Id)
                .FirstOrDefaultAsync();
        }

        // ==========================================
        // BULK IMPORT (CSV / EXCEL DATA KE LIYE)
        // ==========================================
        public async Task AddBulkDataPrincipalsAsync(List<DataPrincipal> dataPrincipals)
        {
            // AddRangeAsync 1000s of records ko ek sath batch banakar DB mein bhejta hai
            await _context.DataPrincipals.AddRangeAsync(dataPrincipals);
            await _context.SaveChangesAsync();
        }
    }
}