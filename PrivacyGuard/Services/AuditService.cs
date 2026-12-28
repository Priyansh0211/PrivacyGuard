using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    public class AuditService : IAuditService
    {
        private readonly IAuditRepository _auditRepository;
        private readonly IMemoryCache _cache;

        // The summary groups the whole audit table, so it is kept for a short while.
        private static readonly TimeSpan SummaryCacheTime = TimeSpan.FromSeconds(60);

        public AuditService(IAuditRepository auditRepository, IMemoryCache cache)
        {
            _auditRepository = auditRepository;
            _cache = cache;
        }

     
           public async Task<List<AuditLogDto>> GetOrganizationLogsAsync(Guid organizationId, BranchScope scope)
        {
            return await _auditRepository.GetLogsByOrganizationAsync(organizationId, scope);
        }

        public async Task<PagedResult<AuditLogDto>> SearchOrganizationLogsAsync(
            Guid organizationId, AuditLogQuery filter, int? page, int? pageSize, BranchScope scope, CancellationToken cancellationToken = default)
        {
            // Up to 500 per page so a CSV export needs few calls.
            var (p, s) = Paging.Normalize(page, pageSize, defaultPageSize: 20, maxPageSize: 500);
            var (rows, total) = await _auditRepository.SearchLogsAsync(organizationId, filter, p, s, scope, cancellationToken);
            return new PagedResult<AuditLogDto> { Items = rows, TotalCount = total, Page = p, PageSize = s };
        }

        public async Task<AuditLogSummaryDto> GetOrganizationLogSummaryAsync(Guid organizationId, BranchScope scope, CancellationToken cancellationToken = default)
        {
            // One cache entry per organisation and per set of branches, so two branches never share numbers.
            var scopeKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope.CacheKey)))[..32];
            var key = "audit-summary:" + organizationId.ToString("N") + ":" + scopeKey;
            if (_cache.TryGetValue(key, out AuditLogSummaryDto? cached) && cached != null)
                return cached;

            var groups = await _auditRepository.GetLogGroupsAsync(organizationId, scope, cancellationToken);
            var summary = new AuditLogSummaryDto
            {
                Total = groups.Sum(g => g.Count),
                Tables = groups.Select(g => g.TableName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                Actions = groups.Select(g => g.ActionType).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                Outcomes = groups.Select(g => g.Outcome).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList()
            };

            foreach (var g in groups)
            {
                switch (ActionKind(g.ActionType))
                {
                    case "create": summary.Create += g.Count; break;
                    case "update": summary.Update += g.Count; break;
                    case "delete": summary.Delete += g.Count; break;
                }
                if (!string.IsNullOrWhiteSpace(g.Outcome) && !g.Outcome.Trim().StartsWith("success", StringComparison.OrdinalIgnoreCase))
                    summary.Failed += g.Count;
            }

            _cache.Set(key, summary, SummaryCacheTime);
            return summary;
        }

        // Same buckets as the audit screen: the last part of the action ("authentication.login" -> "login").
        private static string ActionKind(string action)
        {
            var last = (action ?? string.Empty).Split('.').Last().ToLowerInvariant();
            if (last.Contains("creat") || last.Contains("add") || last.Contains("insert")) return "create";
            if (last.Contains("updat") || last.Contains("modif") || last.Contains("edit") || last.Contains("chang")) return "update";
            if (last.Contains("delet") || last.Contains("remov")) return "delete";
            return "other";
        }

        public Task RecordAuthenticationEventAsync(Guid userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress, string action)
        {
            return _auditRepository.RecordAuthenticationEventAsync(userId, organizationId, actorEmail, actorRole, ipAddress, action);
        }

        public Task RecordImportEventAsync(Guid? userId, Guid organizationId, string action, Guid importId, object details,
            string outcome, CancellationToken cancellationToken = default)
        {
            return _auditRepository.RecordImportEventAsync(userId, organizationId, action, importId, details, outcome, cancellationToken);
        }

        public Task RecordComplianceEventAsync(Guid? userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress,
            string action, Guid complianceJobId, object details, CancellationToken cancellationToken = default)
        {
            return _auditRepository.RecordComplianceEventAsync(userId, organizationId, actorEmail, actorRole, ipAddress,
                action, complianceJobId, details, cancellationToken);
        }
    }
    
}
