using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class BranchScopeRepository : IBranchScopeRepository
    {
        private readonly ApplicationDbContext _context;

        public BranchScopeRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<(bool Found, Guid? UnitId)> GetRecordUnitAsync(Guid organizationId, ScopedRecordKind kind, Guid id,
            CancellationToken cancellationToken = default)
        {
            Guid? principalId;
            switch (kind)
            {
                case ScopedRecordKind.DataPrincipal:
                    principalId = id;
                    break;
                case ScopedRecordKind.ConsentRecord:
                    principalId = await _context.ConsentRecords.AsNoTracking()
                        .Where(c => c.ConsentRecordId == id && c.OrganizationId == organizationId)
                        .Select(c => (Guid?)c.DataPrincipalId).FirstOrDefaultAsync(cancellationToken);
                    if (principalId == null) return (false, null);
                    break;
                case ScopedRecordKind.Grievance:
                    principalId = await _context.Grievances.AsNoTracking()
                        .Where(g => g.Id == id && g.OrganizationId == organizationId)
                        .Select(g => (Guid?)g.DataPrincipalId).FirstOrDefaultAsync(cancellationToken);
                    if (principalId == null) return (false, null);
                    break;
                case ScopedRecordKind.PrivacyRequest:
                    principalId = await _context.PrivacyRequests.AsNoTracking()
                        .Where(r => r.RequestId == id && r.OrganizationId == organizationId)
                        .Select(r => (Guid?)r.DataPrincipalId).FirstOrDefaultAsync(cancellationToken);
                    if (principalId == null) return (false, null);
                    break;
                case ScopedRecordKind.ComplianceJob:
                {
                    var job = await _context.ComplianceJobs.AsNoTracking()
                        .Where(j => j.Id == id && j.OrganizationId == organizationId)
                        .Select(j => new { j.DataPrincipalId }).FirstOrDefaultAsync(cancellationToken);
                    if (job == null) return (false, null);
                    if (job.DataPrincipalId == null) return (true, null);
                    principalId = job.DataPrincipalId;
                    break;
                }
                case ScopedRecordKind.ErasureTask:
                {
                    var step = await _context.ComplianceJobSteps.AsNoTracking()
                        .Where(s => s.Id == id && s.ComplianceJob!.OrganizationId == organizationId)
                        .Select(s => new { s.ComplianceJob!.DataPrincipalId }).FirstOrDefaultAsync(cancellationToken);
                    if (step == null) return (false, null);
                    if (step.DataPrincipalId == null) return (true, null);
                    principalId = step.DataPrincipalId;
                    break;
                }
                default:
                    return (false, null);
            }

            var principal = await _context.DataPrincipals.AsNoTracking()
                .Where(dp => dp.DataPrincipalId == principalId && dp.OrganizationId == organizationId)
                .Select(dp => new { dp.OrgUnitId }).FirstOrDefaultAsync(cancellationToken);
            return principal == null ? (kind != ScopedRecordKind.DataPrincipal, null) : (true, principal.OrgUnitId);
        }
    }
}
