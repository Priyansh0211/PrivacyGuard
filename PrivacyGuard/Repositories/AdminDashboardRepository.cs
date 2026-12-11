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
    public class AdminDashboardRepository : IAdminDashboardRepository
    {
        private readonly ApplicationDbContext _dbContext;

        public AdminDashboardRepository(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<AdminDashboardDto> GetDashboardSummaryAsync(Guid organizationId)
        {
            var currentDate = DateTime.UtcNow;

            // 1. Basic Counts
            var totalUsers = await _dbContext.Users.CountAsync(u => u.OrganizationId == organizationId);

            // PERMANENT FIX: Child table (ConsentDetails) mein check kar rahe hain 
            // ki kisi bhi granular purpose ka status "Withdrawn" ke alawa hai ya nahi.
            var activeConsents = await _dbContext.ConsentRecords.CountAsync(c =>
                c.OrganizationId == organizationId &&
                c.ConsentDetails.Any(d => d.Status != "Withdrawn"));

            // 2. SLA Risk Logic
            // DPDP rule: Request 30 din mein poori honi chahiye. Hum 25 din pe 'Risk' dikhayenge.
            var riskThresholdDate = currentDate.AddDays(-25);

            var allPendingRequests = await _dbContext.PrivacyRequests
                .Where(p => p.OrganizationId == organizationId && p.Status == PrivacyRequestStatus.Submitted)
                .ToListAsync();

            var pendingRequestsCount = allPendingRequests.Count;
            var slaRiskRequestsCount = allPendingRequests.Count(p => p.CreatedAt <= riskThresholdDate);

            var totalBreaches = await _dbContext.DataBreachIncidents.CountAsync(b => b.OrganizationId == organizationId);

            // 3. Campaign Performance
            var activeCampaigns = await _dbContext.Campaigns
                .Where(c => c.OrganizationId == organizationId && c.Status == "Active")
                .ToListAsync();

            var campaignPerformances = new List<CampaignStatsDto>();

            foreach (var campaign in activeCampaigns)
            {
                var responses = await _dbContext.CampaignResponses
                    .Where(r => r.CampaignId == campaign.CampaignId)
                    .ToListAsync();

                campaignPerformances.Add(new CampaignStatsDto
                {
                    CampaignId = campaign.CampaignId,
                    Title = campaign.Title,
                    TotalResponses = responses.Count,
                    AcceptedCount = responses.Count(r => r.ResponseStatus == "Accepted"),
                    RejectedCount = responses.Count(r => r.ResponseStatus == "Rejected"),
                    CompletedCount = responses.Count(r => r.ResponseStatus == "Completed")
                });
            }

            // 4. Recent Breaches (Aakhri 5 incidents)
            var recentBreaches = await _dbContext.DataBreachIncidents
                .Where(b => b.OrganizationId == organizationId)
                .OrderByDescending(b => b.CreatedAt)
                .Take(5)
                .Select(b => new RecentBreachDto
                {
                    Title = "Data Breach Incident",
                    Severity = b.Severity ?? "High",
                    IncidentDate = b.CreatedAt
                })
                .ToListAsync();

            // 5. Calculate Compliance Health Score (DEF-22 / ADM-01, 03 Fix)
            var totalNotices = await _dbContext.Notices.CountAsync(n => n.OrganizationId == organizationId);
            var totalConsents = await _dbContext.ConsentRecords.CountAsync(c => c.OrganizationId == organizationId);
            var totalAllRequests = await _dbContext.PrivacyRequests.CountAsync(p => p.OrganizationId == organizationId);
            var totalCampaigns = await _dbContext.Campaigns.CountAsync(c => c.OrganizationId == organizationId);

            bool hasComplianceData = totalNotices > 0
                                     || totalConsents > 0
                                     || totalAllRequests > 0
                                     || totalBreaches > 0
                                     || totalCampaigns > 0;

            int? healthScore = null;
            string standingLabel = "N/A";

            if (hasComplianceData)
            {
                int calculatedScore = 100 - (pendingRequestsCount * 1) - (slaRiskRequestsCount * 5) - (totalBreaches * 10);
                healthScore = Math.Clamp(calculatedScore, 0, 100);

                standingLabel = healthScore switch
                {
                    >= 80 => "Good Standing",
                    >= 50 => "Needs Attention",
                    _ => "At Risk"
                };
            }

            return new AdminDashboardDto
            {
                ComplianceHealthScore = healthScore,
                StandingLabel = standingLabel,
                TotalUsers = totalUsers,
                ActiveConsents = activeConsents,
                PendingRequests = pendingRequestsCount,
                SlaRiskRequests = slaRiskRequestsCount,
                TotalDataBreaches = totalBreaches,
                CampaignPerformances = campaignPerformances,
                RecentBreaches = recentBreaches
            };
        }
    }
}