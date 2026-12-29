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
    public class ConsentRepository : IConsentRepository
    {
        private readonly ApplicationDbContext _context;

        public ConsentRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        // NAYA METHOD: UI Filters apply karne ke liye
        // NAYA METHOD: UI Filters apply karne ke liye (Permanent Fix with Enums)
        public async Task<IEnumerable<ConsentRecord>> GetFilteredRecordsAsync(
            Guid organizationId, string? reference, string? status, string? purpose, string? channel, DateTime? fromDate, DateTime? toDate,
            BranchScope scope)
        {
            return await BuildFilteredQuery(organizationId, reference, status, purpose, channel, fromDate, toDate, scope)
                .Include(c => c.ConsentDetails)
                .ThenInclude(d => d.ConsentPurpose)
                .AsSplitQuery()
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.ConsentRecordId)
                .ToListAsync();
        }

        public async Task<(List<ConsentRecord> Records, int TotalCount)> GetFilteredRecordsPageAsync(
            Guid organizationId, string? reference, string? status, string? purpose, string? channel, DateTime? fromDate, DateTime? toDate,
            int page, int pageSize, BranchScope scope, string? search = null)
        {
            var query = BuildFilteredQuery(organizationId, reference, status, purpose, channel, fromDate, toDate, scope);

            // Free-text search box: reference, receipt, the person's id or reference code (e.g. a roll number), or a purpose name.
            if (!string.IsNullOrWhiteSpace(search))
            {
                var text = search.Trim();
                if (Guid.TryParse(text, out var principalId))
                    query = query.Where(c => c.DataPrincipalId == principalId || c.ConsentRecordId == principalId);
                else
                    query = query.Where(c => c.ReferenceNumber.Contains(text)
                        || c.ReceiptId.Contains(text)
                        || _context.DataPrincipals.Any(dp => dp.DataPrincipalId == c.DataPrincipalId && dp.ReferenceId.Contains(text))
                        || c.ConsentDetails.Any(d => d.ConsentPurpose.ShortName.Contains(text)));
            }

            var total = await query.CountAsync();
            var records = await query
                // Several rows can share one time (older data, bulk loads). The id breaks the tie, so every row
                // is on exactly one page and the split query loads details for the same rows.
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.ConsentRecordId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Include(c => c.ConsentDetails)
                .ThenInclude(d => d.ConsentPurpose)
                .AsSplitQuery()
                .ToListAsync();
            return (records, total);
        }

        public async Task<ConsentStatsDto> GetStatsAsync(Guid organizationId, DateTime firstMonthStartUtc, DateTime nowUtc,
            BranchScope scope, int topPurposes)
        {
            var records = InBranch(_context.ConsentRecords.AsNoTracking().Where(c => c.OrganizationId == organizationId), scope);
            var activeStatuses = new[] { ConsentStatus.Granted, ConsentStatus.PartiallyGranted };

            var total = await records.CountAsync();
            var active = await records.CountAsync(c => activeStatuses.Contains(c.OverallStatus));
            // A first answer of "No" is stored as Withdrawn version 1: the screen shows it as "declined".
            var withdrawn = await records.CountAsync(c => c.OverallStatus == ConsentStatus.Withdrawn && c.Version > 1);
            var expiredOrDeclined = await records.CountAsync(c => c.OverallStatus == ConsentStatus.Expired
                || (c.OverallStatus == ConsentStatus.Withdrawn && c.Version <= 1));

            var monthRows = await records
                .Where(c => c.CreatedAt >= firstMonthStartUtc)
                .GroupBy(c => new { c.CreatedAt.Year, c.CreatedAt.Month })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    Recorded = g.Count(),
                    StillActive = g.Count(c => activeStatuses.Contains(c.OverallStatus))
                })
                .ToListAsync();

            // A purpose is "allowed" when the answer was Yes and it was not withdrawn or expired (same rule as the screen).
            var details = _context.ConsentDetails.AsNoTracking()
                .Where(d => d.ConsentRecord.OrganizationId == organizationId);
            if (!scope.IsWholeOrganization)
            {
                var units = scope.UnitIds!;
                details = details.Where(d => _context.DataPrincipals.Any(dp => dp.DataPrincipalId == d.ConsentRecord.DataPrincipalId
                    && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value)));
            }

            var totals = await details
                .GroupBy(d => d.ConsentPurposeId)
                .Select(g => new { PurposeId = g.Key, Count = g.Count() })
                .ToListAsync();

            var allowedCounts = await details
                .Where(d => d.Decision == "Yes"
                    && d.Status != "Withdrawn"
                    && d.ConsentRecord.OverallStatus != ConsentStatus.Withdrawn
                    && (d.ExpiryDate == null || d.ExpiryDate >= nowUtc))
                .GroupBy(d => d.ConsentPurposeId)
                .Select(g => new { PurposeId = g.Key, Count = g.Count() })
                .ToListAsync();

            var purposeIds = totals.Select(t => t.PurposeId).ToList();
            var names = await _context.ConsentPurposes.AsNoTracking()
                .Where(p => purposeIds.Contains(p.ConsentPurposeId))
                .Select(p => new { p.ConsentPurposeId, p.ShortName })
                .ToDictionaryAsync(p => p.ConsentPurposeId, p => p.ShortName);
            var allowedById = allowedCounts.ToDictionary(a => a.PurposeId, a => a.Count);

            // Versions of one purpose share a name, so they are added up under that name.
            var allPurposeRows = totals
                .GroupBy(t => names.TryGetValue(t.PurposeId, out var n) && !string.IsNullOrWhiteSpace(n) ? n : "Purpose")
                .Select(g => new ConsentPurposeStatDto
                {
                    Name = g.Key,
                    Total = g.Sum(t => t.Count),
                    Allowed = g.Sum(t => allowedById.TryGetValue(t.PurposeId, out var a) ? a : 0)
                })
                .OrderByDescending(p => p.Total)
                .ThenBy(p => p.Name)
                .ToList();
            // topPurposes = 0: every purpose. Otherwise the biggest ones (the dashboard asks for 6).
            var purposeRows = topPurposes > 0 ? allPurposeRows.Take(topPurposes).ToList() : allPurposeRows;

            var stats = new ConsentStatsDto
            {
                Total = total, Active = active, Withdrawn = withdrawn, ExpiredOrDeclined = expiredOrDeclined,
                Purposes = purposeRows, PurposeCount = allPurposeRows.Count
            };
            for (var m = firstMonthStartUtc; m <= nowUtc; m = m.AddMonths(1))
            {
                var row = monthRows.FirstOrDefault(r => r.Year == m.Year && r.Month == m.Month);
                stats.Months.Add(new ConsentMonthStatDto { MonthStart = m, Recorded = row?.Recorded ?? 0, StillActive = row?.StillActive ?? 0 });
            }
            return stats;
        }

        // Branch users see only records of people in their branch (the person's org unit). People with no unit
        // are left out for them, the same rule as the data principal list.
        private IQueryable<ConsentRecord> InBranch(IQueryable<ConsentRecord> query, BranchScope scope)
        {
            if (scope.IsWholeOrganization) return query;
            var units = scope.UnitIds!;
            return query.Where(c => _context.DataPrincipals.Any(dp => dp.DataPrincipalId == c.DataPrincipalId
                && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value)));
        }

        private IQueryable<ConsentRecord> BuildFilteredQuery(
            Guid organizationId, string? reference, string? status, string? purpose, string? channel, DateTime? fromDate, DateTime? toDate,
            BranchScope scope)
        {
            var query = InBranch(_context.ConsentRecords
                .AsNoTracking()
                .Where(c => c.OrganizationId == organizationId), scope);

            if (!string.IsNullOrEmpty(reference))
            {
                // Seedha ConsentRecord ki property use kar rahe hain
                query = query.Where(c => c.ReferenceNumber.Contains(reference) || c.ReceiptId.Contains(reference));
            }

            if (!string.IsNullOrEmpty(status) && status.ToLower() != "any status")
            {
                // String ko Enum me safe tarike se convert karke compare kar rahe hain
                if (Enum.TryParse<ConsentStatus>(status, true, out var parsedStatus))
                {
                    query = query.Where(c => c.OverallStatus == parsedStatus);
                }
            }

            if (!string.IsNullOrEmpty(channel) && channel.ToLower() != "any channel")
            {
                // String ko Enum me safe tarike se convert karke compare kar rahe hain
                if (Enum.TryParse<ConsentChannel>(channel, true, out var parsedChannel))
                {
                    query = query.Where(c => c.Channel == parsedChannel);
                }
            }

            if (!string.IsNullOrEmpty(purpose) && purpose.ToLower() != "any purpose")
            {
                // 'Name' ki jagah tumhara correct DB column 'ShortName' lagaya hai
                query = query.Where(c => c.ConsentDetails.Any(d => d.ConsentPurpose.ShortName == purpose));
            }

            if (fromDate.HasValue)
            {
                query = query.Where(c => c.CreatedAt >= fromDate.Value);
            }

            if (toDate.HasValue)
            {
                var end = toDate.Value.AddDays(1).AddTicks(-1);
                query = query.Where(c => c.CreatedAt <= end);
            }

            return query;
        }
        public async Task<IEnumerable<ConsentPurpose>> GetPurposesByOrgAsync(Guid organizationId)
        {
            return await _context.ConsentPurposes
                .Include(p => p.Categories)
                    .ThenInclude(c => c.DataCategory) // UI par Category details dikhane ke liye
                .Include(p => p.Processors)
                    .ThenInclude(pr => pr.DataProcessor) // UI par Processor details dikhane ke liye
                .Where(p => p.OrganizationId == organizationId)
                .ToListAsync();
        }
        public async Task<ConsentRecord> AddAsync(ConsentRecord consent)
        {
            await _context.ConsentRecords.AddAsync(consent);
            return consent;
        }

        public async Task<ConsentRecord?> GetByIdAsync(Guid consentRecordId, Guid organizationId)
        {
            return await _context.ConsentRecords
                .Include(c => c.ConsentDetails)
                .FirstOrDefaultAsync(c => c.ConsentRecordId == consentRecordId && c.OrganizationId == organizationId);
        }

        public void Update(ConsentRecord consent)
        {
            _context.ConsentRecords.Update(consent);
        }

        public async Task<IEnumerable<ConsentRecord>> GetHistoryAsync(Guid dataPrincipalId, Guid organizationId)
        {
            return await _context.ConsentRecords
                .Include(c => c.ConsentDetails)
                .ThenInclude(d => d.ConsentPurpose)
                .Where(c => c.DataPrincipalId == dataPrincipalId && c.OrganizationId == organizationId)
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync();
        }

        public async Task<ConsentRecord?> GetLatestConsentByPrincipalIdAsync(Guid dataPrincipalId, Guid organizationId)
        {
            return await _context.ConsentRecords
                .Include(c => c.ConsentDetails)
                .ThenInclude(d => d.ConsentPurpose)
                .Where(c => c.DataPrincipalId == dataPrincipalId && c.OrganizationId == organizationId)
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<int> SaveChangesAsync()
        {
            return await _context.SaveChangesAsync();
        }

        public async Task AddPurposeAsync(ConsentPurpose purpose)
        {
            await _context.ConsentPurposes.AddAsync(purpose);

            if (purpose.Categories != null && purpose.Categories.Any())
            {
                await _context.ConsentPurposeDataCategories.AddRangeAsync(purpose.Categories);
            }
            if (purpose.Processors != null && purpose.Processors.Any())
            {
                await _context.ConsentPurposeDataProcessors.AddRangeAsync(purpose.Processors);
            }

            await _context.SaveChangesAsync();
        }

        public async Task<List<ConsentPurpose>> GetAllPurposesByOrgAsync(Guid organizationId)
        {
            
            return await _context.ConsentPurposes
                .Where(p => p.OrganizationId == organizationId)
                .OrderBy(p => p.ShortName)
                .ToListAsync();
        }
        // ==========================================
        // MASTER DATA (Categories & Processors)
        // ==========================================
        public async Task<IEnumerable<DataCategory>> GetCategoriesAsync(Guid organizationId)
        {
            return await _context.DataCategories
                .Where(c => c.OrganizationId == organizationId)
                .OrderBy(c => c.Name)
                .ToListAsync();
        }

        public async Task<DataCategory> AddCategoryAsync(DataCategory category)
        {
            await _context.DataCategories.AddAsync(category);
            await _context.SaveChangesAsync();
            return category;
        }

        public async Task<IEnumerable<DataProcessor>> GetProcessorsAsync(Guid organizationId)
        {
            return await _context.DataProcessors
                .Where(p => p.OrganizationId == organizationId)
                .OrderBy(p => p.LegalName)
                .ToListAsync();
        }

        public async Task<DataProcessor> AddProcessorAsync(DataProcessor processor)
        {
            await _context.DataProcessors.AddAsync(processor);
            await _context.SaveChangesAsync();
            return processor;
        }
       
        // NAYE METHODS (Edit & History Support)
        public async Task<ConsentPurpose?> GetPurposeByIdAsync(Guid purposeId, Guid organizationId)
        {
            return await _context.ConsentPurposes
                .Include(p => p.Categories)
                .Include(p => p.Processors)
                .FirstOrDefaultAsync(p => p.ConsentPurposeId == purposeId && p.OrganizationId == organizationId);
        }

        public async Task<IEnumerable<ConsentPurpose>> GetPurposeHistoryAsync(string code, Guid organizationId)
        {
            // History nikalne ke liye hum ek hi 'Code' ke saare versions dhoondhte hain (e.g., v1, v2)
            return await _context.ConsentPurposes
                .Where(p => p.Code == code && p.OrganizationId == organizationId)
                .OrderByDescending(p => p.Version)
                .ToListAsync();
        }

        public async Task<DataCategory?> GetCategoryByIdAsync(Guid id, Guid organizationId)
        {
            return await _context.DataCategories
                .FirstOrDefaultAsync(c => c.DataCategoryId == id && c.OrganizationId == organizationId);
        }

        public async Task<DataProcessor?> GetProcessorByIdAsync(Guid id, Guid organizationId)
        {
            return await _context.DataProcessors
                .FirstOrDefaultAsync(p => p.DataProcessorId == id && p.OrganizationId == organizationId);
        }

    }
}