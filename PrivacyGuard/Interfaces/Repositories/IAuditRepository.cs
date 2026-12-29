using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IAuditRepository
    {
        Task<List<AuditLogDto>> GetLogsByOrganizationAsync(Guid organizationId, BranchScope scope);

        Task<(List<AuditLogDto> Rows, int TotalCount)> SearchLogsAsync(
            Guid organizationId, AuditLogQuery filter, int page, int pageSize, BranchScope scope, CancellationToken cancellationToken = default);

        Task<List<AuditLogGroupRow>> GetLogGroupsAsync(Guid organizationId, BranchScope scope, CancellationToken cancellationToken = default);
        Task RecordAuthenticationEventAsync(Guid userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress, string action);

        Task RecordImportEventAsync(Guid? userId, Guid organizationId, string action, Guid importId, object details,
            string outcome, CancellationToken cancellationToken = default);

        // DsarExportDownloaded / ErasureCertificateDownloaded (hash-chained, jaise login events)
        Task RecordComplianceEventAsync(Guid? userId, Guid organizationId, string actorEmail, string actorRole, string? ipAddress,
            string action, Guid complianceJobId, object details, CancellationToken cancellationToken = default);
    }
}
