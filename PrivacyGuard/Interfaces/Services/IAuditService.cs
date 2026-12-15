using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IAuditService
    {
        Task<List<AuditLogDto>> GetOrganizationLogsAsync(Guid organizationId);
        Task RecordAuthenticationEventAsync(Guid userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress, string action);

        // DSAR export ya erasure certificate ka download (personal data / evidence) audit log mein
        Task RecordComplianceEventAsync(Guid? userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress,
            string action, Guid complianceJobId, object details, CancellationToken cancellationToken = default);
    }
}
