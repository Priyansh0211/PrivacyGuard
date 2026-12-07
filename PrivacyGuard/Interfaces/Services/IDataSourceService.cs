using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public record CreateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        DataSourceDbType DbType,
        string ConnectionMode,
        string? DiscoveryConnectionString,
        string? ExecutionConnectionString);

    public record UpdateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        string ConnectionMode,
        string? DiscoveryConnectionString,
        string? ExecutionConnectionString);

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
        DateTime CreatedAtUtc);

    public record ConnectionHealthResult(
        Guid DataSourceId,
        bool IsHealthy,
        string Status,
        string Message,
        DateTime CheckedAtUtc);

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