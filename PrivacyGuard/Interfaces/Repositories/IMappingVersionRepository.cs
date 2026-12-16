using Microsoft.EntityFrameworkCore.Storage;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Mapping versions (Step 4). Changes are saved with SaveChangesAsync.</summary>
    public interface IMappingVersionRepository
    {
        /// <summary>The single version of a source in the given status (Approved or PendingApproval), read-only.</summary>
        Task<MappingVersion?> GetByStatusAsync(
            Guid organizationId,
            Guid dataSourceId,
            MappingVersionStatus status,
            CancellationToken cancellationToken = default);

        /// <summary>Every version of a source in the given status, tracked (used to retire the old Approved one).</summary>
        Task<List<MappingVersion>> GetAllByStatusForUpdateAsync(
            Guid organizationId,
            Guid dataSourceId,
            MappingVersionStatus status,
            CancellationToken cancellationToken = default);

        /// <summary>Every version of the organization that waits for approval, oldest first, with its data source (read-only).</summary>
        Task<List<MappingVersion>> ListPendingByOrganizationAsync(
            Guid organizationId,
            CancellationToken cancellationToken = default);

        /// <summary>All versions of a source, newest first, read-only.</summary>
        Task<List<MappingVersion>> ListAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        /// <summary>One version. tracking=true when it will be changed.</summary>
        Task<MappingVersion?> GetByIdAsync(
            Guid organizationId,
            Guid versionId,
            bool tracking,
            CancellationToken cancellationToken = default);

        /// <summary>Highest version number used by a source so far (0 if none).</summary>
        Task<int> GetLastVersionNumberAsync(
            Guid dataSourceId,
            CancellationToken cancellationToken = default);

        void Add(MappingVersion version);

        Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }
}
