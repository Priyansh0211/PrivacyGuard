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
    public class VendorGovernanceRepository : IVendorGovernanceRepository
    {
        private readonly ApplicationDbContext _context;

        public VendorGovernanceRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<(List<DataProcessor> Items, int TotalCount)> GetVendorsAsync(
            Guid organizationId, string? search, string? lifecycleStatus, string? riskLevel,
            int page, int pageSize, CancellationToken ct = default)
        {
            var query = _context.DataProcessors
                .AsNoTracking()
                .Include(v => v.BusinessOwner)
                .Include(v => v.Contracts)
                .Include(v => v.SubProcessors)
                .Where(v => v.OrganizationId == organizationId);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(v =>
                    v.Processor.Contains(term) ||
                    v.Code.Contains(term) ||
                    v.LegalName.Contains(term));
            }

            if (!string.IsNullOrWhiteSpace(lifecycleStatus))
                query = query.Where(v => v.LifecycleStatus == lifecycleStatus.Trim());

            if (!string.IsNullOrWhiteSpace(riskLevel))
                query = query.Where(v => v.CurrentRiskLevel == riskLevel.Trim());

            var totalCount = await query.CountAsync(ct);

            var items = await query
                .OrderByDescending(v => v.UpdatedAtUtc)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return (items, totalCount);
        }

        public async Task<DataProcessor?> GetVendorWithDetailsAsync(Guid organizationId, Guid vendorId, CancellationToken ct = default)
        {
            return await _context.DataProcessors
                .AsNoTracking()
                .Include(v => v.BusinessOwner)
                .Include(v => v.RiskAssessments)
                .Include(v => v.SubProcessors)
                .Include(v => v.Contracts)
                .Include(v => v.Reviews)
                .Include(v => v.Offboardings)
                .FirstOrDefaultAsync(v => v.OrganizationId == organizationId && v.DataProcessorId == vendorId, ct);
        }

        public async Task<DataProcessor?> GetVendorForUpdateAsync(
            Guid organizationId, Guid vendorId, bool includeRelations = false, CancellationToken ct = default)
        {
            IQueryable<DataProcessor> query = _context.DataProcessors;

            if (includeRelations)
            {
                query = query
                    .Include(v => v.RiskAssessments)
                    .Include(v => v.Contracts);
            }

            return await query.FirstOrDefaultAsync(
                v => v.OrganizationId == organizationId && v.DataProcessorId == vendorId, ct);
        }

        public async Task<bool> VendorCodeExistsAsync(Guid organizationId, string normalizedCode, CancellationToken ct = default)
        {
            return await _context.DataProcessors
                .AnyAsync(v => v.OrganizationId == organizationId && v.Code == normalizedCode, ct);
        }

        public async Task AddVendorAsync(DataProcessor vendor, CancellationToken ct = default)
        {
            await _context.DataProcessors.AddAsync(vendor, ct);
        }

        public async Task AddRiskAssessmentAsync(VendorRiskAssessment assessment, CancellationToken ct = default)
        {
            await _context.VendorRiskAssessments.AddAsync(assessment, ct);
        }

        public async Task<VendorRiskAssessment?> GetRiskAssessmentAsync(
            Guid organizationId, Guid vendorId, Guid assessmentId, CancellationToken ct = default)
        {
            return await _context.VendorRiskAssessments
                .Include(a => a.DataProcessor)
                .FirstOrDefaultAsync(a =>
                    a.OrganizationId == organizationId &&
                    a.DataProcessorId == vendorId &&
                    a.VendorRiskAssessmentId == assessmentId, ct);
        }

        public async Task AddSubProcessorAsync(SubProcessor subProcessor, CancellationToken ct = default)
        {
            await _context.SubProcessors.AddAsync(subProcessor, ct);
        }

        public async Task<SubProcessor?> GetSubProcessorAsync(
            Guid organizationId, Guid parentVendorId, Guid subProcessorId, CancellationToken ct = default)
        {
            return await _context.SubProcessors
                .FirstOrDefaultAsync(s =>
                    s.OrganizationId == organizationId &&
                    s.ParentDataProcessorId == parentVendorId &&
                    s.SubProcessorId == subProcessorId, ct);
        }

        public async Task AddContractAsync(VendorContract contract, CancellationToken ct = default)
        {
            await _context.VendorContracts.AddAsync(contract, ct);
        }

        public async Task<List<VendorContract>> GetActiveOrExpiringContractsAsync(CancellationToken ct = default)
        {
            return await _context.VendorContracts
                .Include(c => c.DataProcessor)
                .Where(c => c.Status == "Active" || c.Status == "ExpiringSoon")
                .ToListAsync(ct);
        }

        public async Task<List<VendorContract>> GetVendorActiveContractsAsync(
            Guid organizationId, Guid vendorId, CancellationToken ct = default)
        {
            return await _context.VendorContracts
                .Where(c => c.OrganizationId == organizationId &&
                            c.DataProcessorId == vendorId &&
                            (c.Status == "Active" || c.Status == "ExpiringSoon"))
                .ToListAsync(ct);
        }

        public void AddNotification(Notification notification)
        {
            _context.Notifications.Add(notification);
        }

        public async Task AddReviewAsync(VendorReview review, CancellationToken ct = default)
        {
            await _context.VendorReviews.AddAsync(review, ct);
        }

        public async Task<VendorReview?> GetReviewAsync(
            Guid organizationId, Guid vendorId, Guid reviewId, CancellationToken ct = default)
        {
            return await _context.VendorReviews
                .Include(r => r.DataProcessor)
                .FirstOrDefaultAsync(r =>
                    r.OrganizationId == organizationId &&
                    r.DataProcessorId == vendorId &&
                    r.VendorReviewId == reviewId, ct);
        }

        public async Task AddOffboardingAsync(VendorOffboarding offboarding, CancellationToken ct = default)
        {
            await _context.VendorOffboardings.AddAsync(offboarding, ct);
        }

        public async Task<VendorOffboarding?> GetOffboardingAsync(
            Guid organizationId, Guid vendorId, Guid offboardingId, CancellationToken ct = default)
        {
            return await _context.VendorOffboardings
                .Include(o => o.DataProcessor)
                .FirstOrDefaultAsync(o =>
                    o.OrganizationId == organizationId &&
                    o.DataProcessorId == vendorId &&
                    o.VendorOffboardingId == offboardingId, ct);
        }

        public async Task SaveChangesAsync(CancellationToken ct = default)
        {
            await _context.SaveChangesAsync(ct);
        }

        // VendorGovernanceRepository.cs में जोड़ें:
        public async Task<bool> UserBelongsToOrgAsync(Guid organizationId, Guid userId, CancellationToken ct = default)
        {
            return await _context.Users.AnyAsync(u =>
                u.OrganizationId == organizationId &&
                u.UserId == userId &&
                u.IsActive, ct);
        }

        public async Task<List<Guid>> FilterValidSystemIdsAsync(Guid organizationId, IEnumerable<Guid> systemIds, CancellationToken ct = default)
        {
            var idList = systemIds.Distinct().ToList();
            if (idList.Count == 0) return new List<Guid>();

            var validDsIds = await _context.DataSourceConfigs
                .Where(ds => ds.OrganizationId == organizationId && idList.Contains(ds.Id))
                .Select(ds => ds.Id)
                .ToListAsync(ct);

            var validInvIds = await _context.DataInventories
                .Where(di => di.OrganizationId == organizationId && idList.Contains(di.DataInventoryId))
                .Select(di => di.DataInventoryId)
                .ToListAsync(ct);

            return validDsIds.Union(validInvIds).ToList();
        }
        public async Task<List<VendorReview>> GetOverdueScheduledReviewsAsync(DateTime utcNow, CancellationToken ct = default)
        {
            return await _context.VendorReviews
                .Include(r => r.DataProcessor)
                .Where(r => (r.Status == "Scheduled" || r.Status == "InProgress") && r.ScheduledDateUtc < utcNow)
                .ToListAsync(ct);
        }

        public async Task<int> RevokeVendorConnectedCredentialsAsync(
            Guid organizationId, IEnumerable<Guid> connectedSystemIds, CancellationToken ct = default)
        {
            var ids = connectedSystemIds.Distinct().ToList();
            if (ids.Count == 0) return 0;

            var creds = await _context.ProviderCredentials
                .Where(c => c.OrganizationId == organizationId && ids.Contains(c.DataSourceId) && c.IsActive)
                .ToListAsync(ct);

            foreach (var cred in creds)
            {
                cred.IsActive = false;
            }

            return creds.Count;
        }
    }
}