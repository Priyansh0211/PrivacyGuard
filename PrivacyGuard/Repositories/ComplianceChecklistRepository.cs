using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class ComplianceChecklistRepository : IComplianceChecklistRepository
    {
        private readonly ApplicationDbContext _context;

        public ComplianceChecklistRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<ComplianceChecklistCounts> GetCountsAsync(Guid organizationId)
        {
            var inventoryCount = await _context.DataInventories
                .CountAsync(item => item.OrganizationId == organizationId);
            var publishedNoticeCount = await _context.Notices
                .CountAsync(item => item.OrganizationId == organizationId &&
                    item.PublishedAt != null && item.Status.ToLower() == "published");
            var consentRecordCount = await _context.ConsentRecords
                .CountAsync(item => item.OrganizationId == organizationId);
            var processorCount = await _context.DataProcessors
                .CountAsync(item => item.OrganizationId == organizationId);
            var activeRetentionPolicyCount = await _context.RetentionPolicies
                .CountAsync(item => item.OrganizationId == organizationId && item.IsActive);
            var privacyRequestCount = await _context.PrivacyRequests
                .CountAsync(item => item.OrganizationId == organizationId);
            var openPrivacyRequestCount = await _context.PrivacyRequests
                .CountAsync(item => item.OrganizationId == organizationId &&
                    item.Status != PrivacyRequestStatus.Fulfilled &&
                    item.Status != PrivacyRequestStatus.Rejected &&
                    item.Status != PrivacyRequestStatus.Withdrawn &&
                    item.Status != PrivacyRequestStatus.Expired);
            var grievanceCount = await _context.Grievances
                .CountAsync(item => item.OrganizationId == organizationId);
            var openGrievanceCount = await _context.Grievances
                .CountAsync(item => item.OrganizationId == organizationId &&
                    item.Status.ToLower() != "closed" && item.Status.ToLower() != "resolved");
            var breachCount = await _context.DataBreachIncidents
                .CountAsync(item => item.OrganizationId == organizationId);
            var openBreachCount = await _context.DataBreachIncidents
                .CountAsync(item => item.OrganizationId == organizationId && item.Status.ToLower() != "closed");
            var dpiaCount = await _context.DpiaRecords
                .CountAsync(item => item.OrganizationId == organizationId);
            var approvedDpiaCount = await _context.DpiaRecords
                .CountAsync(item => item.OrganizationId == organizationId && item.Status.ToLower() == "approved");
            var overdueDpiaCount = await _context.DpiaRecords
                .CountAsync(item => item.OrganizationId == organizationId &&
                    item.Status.ToLower() == "approved" && item.NextReviewDate < DateTime.UtcNow);
            var auditEventCount = await _context.AuditLogs
                .CountAsync(item => item.OrganizationId == organizationId);

            return new ComplianceChecklistCounts(
                inventoryCount, publishedNoticeCount, consentRecordCount, processorCount, activeRetentionPolicyCount,
                privacyRequestCount, openPrivacyRequestCount, grievanceCount, openGrievanceCount,
                breachCount, openBreachCount, dpiaCount, approvedDpiaCount, overdueDpiaCount, auditEventCount);
        }
    }
}
