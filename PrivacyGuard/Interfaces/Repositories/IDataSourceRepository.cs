using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IDataSourceRepository
    {
        Task<List<DataSourceConfig>> GetAllByOrganizationAsync(
            Guid organizationId,
            Guid? orgUnitId = null,
            CancellationToken cancellationToken = default);

        Task<DataSourceConfig?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        /// <summary>Active source by id, without its field mappings. tracking=false for read-only use.</summary>
        Task<DataSourceConfig?> FindActiveAsync(
            Guid id,
            Guid organizationId,
            bool tracking = true,
            CancellationToken cancellationToken = default);

        Task<DataSourceConfig?> GetByNameAsync(
            string sourceName,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<DataSourceConfig> CreateAsync(
            DataSourceConfig entity,
            CancellationToken cancellationToken = default);

        Task<DataSourceConfig> UpdateAsync(
            DataSourceConfig entity,
            CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}