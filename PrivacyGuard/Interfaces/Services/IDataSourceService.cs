using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>A login for the source. On edit, a blank Password keeps the saved one (same username only).</summary>
    public record SourceCredentialRequest(
        string? Username,
        string? Password);

    /// <summary>
    /// Direct DB: send Host/Port/DatabaseName + Discovery (read-only login).
    /// Execution (write login) is optional and is normally added after the mapping is approved.
    /// DiscoveryConnectionString/ExecutionConnectionString are kept only for older clients (SQL Server).
    /// </summary>
    public record CreateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        DataSourceDbType DbType,
        string? ConnectionMode,
        string? Host = null,
        int? Port = null,
        string? DatabaseName = null,
        bool TrustServerCertificate = false,
        SourceCredentialRequest? Discovery = null,
        SourceCredentialRequest? Execution = null,
        string? DiscoveryConnectionString = null,
        string? ExecutionConnectionString = null);

    /// <summary>Null fields keep the saved value. RemoveExecution=true deletes the saved write login.</summary>
    public record UpdateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        string? ConnectionMode,
        string? Host = null,
        int? Port = null,
        string? DatabaseName = null,
        bool? TrustServerCertificate = null,
        SourceCredentialRequest? Discovery = null,
        SourceCredentialRequest? Execution = null,
        bool RemoveExecution = false,
        string? DiscoveryConnectionString = null,
        string? ExecutionConnectionString = null);

    public record DataSourceResponse(
        Guid Id,
        Guid OrganizationId,
        Guid? OrgUnitId,
        string SourceName,
        DataSourceDbType DbType,
        string ConnectionMode,
        bool HasDiscoveryConnection,
        bool HasExecutionConnection,
        string LastHealthStatus,
        DateTime? LastCheckedAtUtc,
        DateTime CreatedAtUtc,
        string? Host,
        int? Port,
        string? DatabaseName,
        string? DiscoveryUsername,
        string? ExecutionUsername,
        bool TrustServerCertificate,
        string? ServerVersion,
        bool? DiscoveryLoginCanWrite,
        DateTime? LastInventoryScanAtUtc);

    public record ConnectionHealthResult(
        Guid DataSourceId,
        bool IsHealthy,
        string Status,
        string Message,
        DateTime CheckedAtUtc,
        string? ServerVersion = null,
        bool? DiscoveryLoginCanWrite = null,
        bool? ExecutionHealthy = null,
        string? Warning = null);

    public interface IDataSourceService
    {
        Task<List<DataSourceResponse>> GetAllAsync(
            Guid organizationId,
            Guid? orgUnitId = null,
            CancellationToken cancellationToken = default);

        Task<DataSourceResponse?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<DataSourceResponse> CreateAsync(
            Guid organizationId,
            CreateDataSourceRequest request,
            CancellationToken cancellationToken = default);

        Task<DataSourceResponse?> UpdateAsync(
            Guid id,
            Guid organizationId,
            UpdateDataSourceRequest request,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ConnectionHealthResult> TestConnectionAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}