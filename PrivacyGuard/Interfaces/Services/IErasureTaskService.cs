using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Erasure on a Direct DB source without writing to it: Kavach reads (read-only login) where the person's data
    /// is, gives the system owner a task, and after the owner confirms reads again to check the values are gone.
    /// </summary>
    public interface IErasureTaskService
    {
        Task<ErasureTaskBuildResult> BuildAsync(ComplianceJob job, DataSourceConfig dataSource,
            IReadOnlyList<SchemaFieldMapping> eraseMappings, IReadOnlyList<SchemaFieldMapping> keepMappings,
            CancellationToken cancellationToken);

        Task<PagedResult<ErasureTaskListItem>> ListAsync(Guid organizationId, bool openOnly, int? page, int? pageSize,
            CancellationToken cancellationToken);

        Task<int> CountOpenAsync(Guid organizationId, CancellationToken cancellationToken);

        Task<ErasureTaskDetail?> GetAsync(Guid organizationId, Guid stepId, CancellationToken cancellationToken);

        Task<ErasureTaskCheckResult?> CheckAsync(Guid organizationId, Guid stepId, CancellationToken cancellationToken);

        Task<ErasureTaskDoneResult?> MarkDoneAsync(Guid organizationId, Guid stepId, Guid? userId, ErasureTaskDoneRequest request,
            CancellationToken cancellationToken);
    }
}
