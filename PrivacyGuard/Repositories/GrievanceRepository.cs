using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PrivacyGuard.Repositories
{
    public class GrievanceRepository : IGrievanceRepository
    {
        private readonly ApplicationDbContext _context;
        public GrievanceRepository(ApplicationDbContext context) { _context = context; }

        public async Task<Grievance> CreateGrievanceAsync(Grievance grievance)
        {
            _context.Grievances.Add(grievance);
            await _context.SaveChangesAsync();
            return grievance;
        }

        // Admin ke liye (Saari tickets)
        // Branch users see grievances of people in their branch (the person's org unit).
        private IQueryable<Grievance> InBranch(IQueryable<Grievance> query, BranchScope scope)
        {
            if (scope.IsWholeOrganization) return query;
            var units = scope.UnitIds!;
            return query.Where(g => _context.DataPrincipals.Any(dp => dp.DataPrincipalId == g.DataPrincipalId
                && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value)));
        }

        public async Task<List<Grievance>> GetAllGrievancesAsync(Guid organizationId, BranchScope scope)
        {
            return await InBranch(_context.Grievances
                .AsNoTracking()
                .Include(g => g.DataPrincipal)
                .Where(g => g.OrganizationId == organizationId), scope)
                .OrderByDescending(g => g.CreatedAt)
                .ThenByDescending(g => g.Id)
                .ToListAsync();
        }

 
        public async Task<(List<Grievance> Rows, int TotalCount)> GetGrievancesPageAsync(
            Guid organizationId, string? search, string? status, string? severity, int page, int pageSize, BranchScope scope)
        {
            var query = InBranch(_context.Grievances.AsNoTracking().Where(g => g.OrganizationId == organizationId), scope);

            if (!string.IsNullOrWhiteSpace(status))
            {
                // "In Progress" may be stored as "InProgress".
                var s = status.Trim();
                var compact = s.Replace(" ", "");
                query = query.Where(g => g.Status == s || g.Status == compact);
            }
            if (!string.IsNullOrWhiteSpace(severity))
                query = query.Where(g => g.Severity == severity.Trim());
            if (!string.IsNullOrWhiteSpace(search))
            {
                var text = search.Trim();
                // Ticket number, subject, or the person's reference code (e.g. roll number).
                query = query.Where(g => g.ReferenceId.Contains(text) || g.Subject.Contains(text)
                    || (g.DataPrincipal != null && g.DataPrincipal.ReferenceId.Contains(text)));
            }

            var total = await query.CountAsync();
            var rows = await query
                .OrderByDescending(g => g.CreatedAt)
                .ThenByDescending(g => g.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Include(g => g.DataPrincipal)
                .ToListAsync();
            return (rows, total);
        }

        public async Task<Dictionary<string, int>> GetStatusCountsAsync(Guid organizationId, BranchScope scope)
        {
            return await InBranch(_context.Grievances.AsNoTracking()
                .Where(g => g.OrganizationId == organizationId), scope)
                .GroupBy(g => g.Status)
                .Select(x => new { Status = x.Key, Count = x.Count() })
                .ToDictionaryAsync(x => x.Status ?? "", x => x.Count);
        }

        public async Task<List<Grievance>> GetMyGrievancesAsync(Guid userId, Guid organizationId)
        {
            return await _context.Grievances
                .Include(g => g.DataPrincipal)
                .Where(g => g.OrganizationId == organizationId && g.DataPrincipalId == userId)
                .OrderByDescending(g => g.CreatedAt)
                .ToListAsync();
        }

        public async Task<Grievance?> GetGrievanceByIdAsync(Guid id, Guid organizationId)
        {
            return await _context.Grievances
                .Include(g => g.DataPrincipal)
                .Include(g => g.Messages)
                .FirstOrDefaultAsync(g => g.Id == id && g.OrganizationId == organizationId);
        }

        public async Task AddMessageAsync(GrievanceMessage message)
        {
            _context.GrievanceMessages.Add(message);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateGrievanceAsync(Grievance grievance)
        {
            _context.Grievances.Update(grievance);
            await _context.SaveChangesAsync();
        }
    }
}