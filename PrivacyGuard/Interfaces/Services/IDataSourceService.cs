using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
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

        /// <summary>Step 8: the databases this login may open on the server. Throws ArgumentException / InvalidOperationException (safe to show).</summary>
        Task<DiscoverDatabasesResponse> DiscoverDatabasesAsync(
            Guid organizationId,
            DiscoverDatabasesRequest request,
            CancellationToken cancellationToken = default);

        /// <summary>Step 8: one data source per chosen database. A failure of one database does not stop the others.</summary>
        Task<BulkCreateDataSourcesResponse> CreateBulkAsync(
            Guid organizationId,
            BulkCreateDataSourcesRequest request,
            CancellationToken cancellationToken = default);

        Task<ConnectionHealthResult> TestConnectionAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}