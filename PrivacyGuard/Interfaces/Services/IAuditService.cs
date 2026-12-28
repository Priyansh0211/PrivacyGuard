using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IAuditService
    {
        Task<List<AuditLogDto>> GetOrganizationLogsAsync(Guid organizationId, BranchScope scope);
        Task<PagedResult<AuditLogDto>> SearchOrganizationLogsAsync(Guid organizationId, AuditLogQuery filter, int? page, int? pageSize, BranchScope scope, CancellationToken cancellationToken = default);
        Task<AuditLogSummaryDto> GetOrganizationLogSummaryAsync(Guid organizationId, BranchScope scope, CancellationToken cancellationToken = default);
        Task RecordAuthenticationEventAsync(Guid userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress, string action);

        Task RecordImportEventAsync(Guid? userId, Guid organizationId, string action, Guid importId, object details,
            string outcome, CancellationToken cancellationToken = default);

        // DSAR export ya erasure certificate ka download (personal data / evidence) audit log mein
        Task RecordComplianceEventAsync(Guid? userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress,
            string action, Guid complianceJobId, object details, CancellationToken cancellationToken = default);
    }
}
