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

        public async Task<List<AuditLogDto>> GetLogsByOrganizationAsync(Guid organizationId)
        {
            return await ToRows(_context.AuditLogs
                    .AsNoTracking()
                    .Where(log => log.OrganizationId == organizationId)
                    .OrderByDescending(log => log.SequenceNumber))
                .ToListAsync();
        }

        public async Task<(List<AuditLogDto> Rows, int TotalCount)> SearchLogsAsync(
            Guid organizationId, AuditLogQuery filter, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var query = _context.AuditLogs.AsNoTracking().Where(log => log.OrganizationId == organizationId);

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

        public async Task<List<AuditLogGroupRow>> GetLogGroupsAsync(Guid organizationId, CancellationToken cancellationToken = default)
        {
            return await _context.AuditLogs
                .AsNoTracking()
                .Where(log => log.OrganizationId == organizationId)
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