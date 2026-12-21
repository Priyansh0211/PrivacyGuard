using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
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

        public async Task<List<AuditLog>> GetLogsByOrganizationAsync(Guid organizationId)
        {
            return await _context.AuditLogs
                .Where(log => log.OrganizationId == organizationId)
                .OrderByDescending(log => log.SequenceNumber)
                .ToListAsync();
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