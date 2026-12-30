using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class DataSharingRepository : IDataSharingRepository
    {
        private readonly ApplicationDbContext _context;

        public DataSharingRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<(List<DataSharingRequest> Items, int TotalCount)> GetRequestsAsync(
            Guid organizationId, string? sharingType, string? status, string? search,
            int page, int pageSize, CancellationToken ct = default)
        {
            var query = _context.DataSharingRequests
                .AsNoTracking()
                .Include(r => r.RequestedByUser)
                .Include(r => r.Approvals)
                .Include(r => r.Disclosures)
                    .ThenInclude(d => d.Evidence)
                .Where(r => r.OrganizationId == organizationId);

            if (!string.IsNullOrWhiteSpace(sharingType))
                query = query.Where(r => r.SharingType == sharingType.Trim());

            if (!string.IsNullOrWhiteSpace(status))
                query = query.Where(r => r.Status == status.Trim());

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(r =>
                    r.ReferenceNumber.Contains(term) ||
                    r.Title.Contains(term) ||
                    r.RecipientName.Contains(term));
            }

            var totalCount = await query.CountAsync(ct);

            var items = await query
                .OrderByDescending(r => r.CreatedAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return (items, totalCount);
        }

        public async Task<DataSharingRequest?> GetRequestWithDetailsAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default)
        {
            return await _context.DataSharingRequests
                .AsNoTracking()
                .Include(r => r.RequestedByUser)
                .Include(r => r.Approvals)
                .Include(r => r.Disclosures)
                    .ThenInclude(d => d.Evidence)
                .FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.DataSharingRequestId == requestId, ct);
        }

        public async Task<DataSharingRequest?> GetRequestForUpdateAsync(
            Guid organizationId, Guid requestId, bool includeApprovals = false, CancellationToken ct = default)
        {
            IQueryable<DataSharingRequest> query = _context.DataSharingRequests;

            if (includeApprovals)
                query = query.Include(r => r.Approvals);

            return await query.FirstOrDefaultAsync(
                r => r.OrganizationId == organizationId && r.DataSharingRequestId == requestId, ct);
        }

        public async Task<DataProcessor?> GetDataProcessorAsync(
            Guid organizationId, Guid processorId, CancellationToken ct = default)
        {
            return await _context.DataProcessors
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.OrganizationId == organizationId && v.DataProcessorId == processorId, ct);
        }

        public async Task<ConsentPurpose?> GetConsentPurposeAsync(
            Guid organizationId, Guid purposeId, CancellationToken ct = default)
        {
            return await _context.ConsentPurposes
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.ConsentPurposeId == purposeId, ct);
        }

        public async Task AddRequestAsync(DataSharingRequest request, CancellationToken ct = default)
        {
            await _context.DataSharingRequests.AddAsync(request, ct);
        }

        public async Task AddApprovalsAsync(IEnumerable<SharingApproval> approvals, CancellationToken ct = default)
        {
            await _context.SharingApprovals.AddRangeAsync(approvals, ct);
        }

        public async Task AddDisclosureAsync(DisclosureRecord disclosure, CancellationToken ct = default)
        {
            await _context.DisclosureRecords.AddAsync(disclosure, ct);
        }

        public async Task AddEvidenceAsync(DisclosureEvidence evidence, CancellationToken ct = default)
        {
            await _context.DisclosureEvidences.AddAsync(evidence, ct);
        }

        public async Task<DisclosureRecord?> GetDisclosureWithEvidenceForUpdateAsync(
            Guid organizationId, Guid disclosureId, CancellationToken ct = default)
        {
            return await _context.DisclosureRecords
                .Include(d => d.Evidence)
                .FirstOrDefaultAsync(d => d.OrganizationId == organizationId && d.DisclosureRecordId == disclosureId, ct);
        }

        public async Task<(List<DisclosureRecord> Items, int TotalCount)> GetSharingRegisterAsync(
            Guid organizationId, string? sharingType, string? search,
            int page, int pageSize, CancellationToken ct = default)
        {
            var query = _context.DisclosureRecords
                .AsNoTracking()
                .Include(d => d.Evidence)
                .Where(d => d.OrganizationId == organizationId);

            if (!string.IsNullOrWhiteSpace(sharingType))
                query = query.Where(d => d.SharingType == sharingType.Trim());

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(d =>
                    d.DisclosureReference.Contains(term) ||
                    d.RecipientName.Contains(term) ||
                    (d.SourceDepartment != null && d.SourceDepartment.Contains(term)));
            }

            var totalCount = await query.CountAsync(ct);

            var items = await query
                .OrderByDescending(d => d.DisclosedAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return (items, totalCount);
        }

        public async Task SaveChangesAsync(CancellationToken ct = default)
        {
            await _context.SaveChangesAsync(ct);
        }
    }
}