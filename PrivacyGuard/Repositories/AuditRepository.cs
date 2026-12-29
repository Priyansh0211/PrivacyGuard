using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class AuditRepository : IAuditRepository
    {
        private readonly ApplicationDbContext _context;

        public AuditRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        // Only the columns the list shows. OldValues/NewValues can be large and are left in the database
        // (NewValues is read only for import events, whose details the list shows).
        private static IQueryable<AuditLogDto> ToRows(IQueryable<AuditLog> query) =>
            query.Select(l => new AuditLogDto
            {
                Seq = l.SequenceNumber,
                When = l.Timestamp,
                Action = l.ActionType,
                Entity = l.TableName + " " + l.PrimaryKey,
                Actor = (l.ActorEmail ?? "") + "\n" + (l.ActorRole ?? ""),
                IpAddress = l.IpAddress,
                Outcome = l.Outcome,
                EntryHash = l.EntryHash,
                Details = l.TableName == "DataImports" ? l.NewValues : null
            });

        // Branch users see what was done by people of their branch: staff in those units, or data principals
        // in those units. Entries with no user (system jobs) and entries by people outside are left out for them.
        private IQueryable<AuditLog> InBranch(IQueryable<AuditLog> query, BranchScope scope)
        {
            if (scope.IsWholeOrganization) return query;
            var units = scope.UnitIds!;
            return query.Where(log => log.UserId != null && (
                _context.Users.Any(u => u.UserId == log.UserId && u.OrgUnitId != null && units.Contains(u.OrgUnitId.Value)) ||
                _context.DataPrincipals.Any(dp => dp.DataPrincipalId == log.UserId && dp.OrgUnitId != null && units.Contains(dp.OrgUnitId.Value))));
        }

        public async Task<List<AuditLogDto>> GetLogsByOrganizationAsync(Guid organizationId, BranchScope scope)
        {
            return await ToRows(InBranch(_context.AuditLogs
                    .AsNoTracking()
                    .Where(log => log.OrganizationId == organizationId), scope)
                    .OrderByDescending(log => log.SequenceNumber)
                    .ThenByDescending(log => log.Id))
                .ToListAsync();
        }

        public async Task<(List<AuditLogDto> Rows, int TotalCount)> SearchLogsAsync(
            Guid organizationId, AuditLogQuery filter, int page, int pageSize, BranchScope scope, CancellationToken cancellationToken = default)
        {
            var query = InBranch(_context.AuditLogs.AsNoTracking().Where(log => log.OrganizationId == organizationId), scope);

            if (!string.IsNullOrWhiteSpace(filter.Action))
                query = query.Where(log => log.ActionType == filter.Action);
            if (!string.IsNullOrWhiteSpace(filter.Table))
                query = query.Where(log => log.TableName == filter.Table);
            if (!string.IsNullOrWhiteSpace(filter.Outcome))
                query = query.Where(log => log.Outcome == filter.Outcome);
            if (filter.From.HasValue)
                query = query.Where(log => log.Timestamp >= filter.From.Value);
            if (filter.To.HasValue)
                query = query.Where(log => log.Timestamp <= filter.To.Value);

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var text = filter.Search.Trim();
                var isNumber = long.TryParse(text, out var seq);
                query = query.Where(log =>
                    (isNumber && log.SequenceNumber == seq) ||
                    log.TableName.Contains(text) ||
                    log.PrimaryKey.Contains(text) ||
                    log.ActionType.Contains(text) ||
                    log.Outcome.Contains(text) ||
                    (log.ActorEmail != null && log.ActorEmail.Contains(text)) ||
                    (log.ActorRole != null && log.ActorRole.Contains(text)) ||
                    (log.IpAddress != null && log.IpAddress.Contains(text)) ||
                    log.EntryHash.StartsWith(text));
            }

            var total = await query.CountAsync(cancellationToken);
            var rows = await ToRows(query
                    .OrderByDescending(log => log.SequenceNumber)
                    .ThenByDescending(log => log.Id)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize))
                .ToListAsync(cancellationToken);

            return (rows, total);
        }

        public async Task<List<AuditLogGroupRow>> GetLogGroupsAsync(Guid organizationId, BranchScope scope, CancellationToken cancellationToken = default)
        {
            return await InBranch(_context.AuditLogs
                .AsNoTracking()
                .Where(log => log.OrganizationId == organizationId), scope)
                .GroupBy(log => new { log.TableName, log.ActionType, log.Outcome })
                .Select(g => new AuditLogGroupRow
                {
                    TableName = g.Key.TableName,
                    ActionType = g.Key.ActionType,
                    Outcome = g.Key.Outcome,
                    Count = g.Count()
                })
                .ToListAsync(cancellationToken);
        }

        public Task RecordAuthenticationEventAsync(Guid userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress, string action)
        {
            return _context.RecordAuthenticationEventAsync(userId, organizationId, actorEmail, actorRole, ipAddress, action);
        }

        public Task RecordImportEventAsync(Guid? userId, Guid organizationId, string action, Guid importId, object details,
            string outcome, CancellationToken cancellationToken = default)
        {
            return _context.RecordImportEventAsync(userId, organizationId, action, importId, details, outcome, cancellationToken);
        }

        public Task RecordComplianceEventAsync(Guid? userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress,
            string action, Guid complianceJobId, object details, CancellationToken cancellationToken = default)
        {
            return _context.RecordComplianceEventAsync(userId, organizationId, actorEmail, actorRole, ipAddress,
                action, complianceJobId, details, cancellationToken);
        }
    }
}