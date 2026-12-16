using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class MappingVersionRepository : IMappingVersionRepository
    {
        private readonly ApplicationDbContext _context;

        public MappingVersionRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<MappingVersion?> GetByStatusAsync(
            Guid organizationId,
            Guid dataSourceId,
            MappingVersionStatus status,
            CancellationToken cancellationToken = default)
        {
            return await _context.MappingVersions.AsNoTracking()
                .FirstOrDefaultAsync(v => v.DataSourceId == dataSourceId && v.OrganizationId == organizationId
                                          && v.Status == status, cancellationToken);
        }

        public async Task<List<MappingVersion>> GetAllByStatusForUpdateAsync(
            Guid organizationId,
            Guid dataSourceId,
            MappingVersionStatus status,
            CancellationToken cancellationToken = default)
        {
            return await _context.MappingVersions
                .Where(v => v.DataSourceId == dataSourceId && v.OrganizationId == organizationId && v.Status == status)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<MappingVersion>> ListPendingByOrganizationAsync(
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.MappingVersions.AsNoTracking()
                .Include(v => v.DataSource)
                .Where(v => v.OrganizationId == organizationId && v.Status == MappingVersionStatus.PendingApproval)
                .OrderBy(v => v.SubmittedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<MappingVersion>> ListAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.MappingVersions.AsNoTracking()
                .Where(v => v.DataSourceId == dataSourceId && v.OrganizationId == organizationId)
                .OrderByDescending(v => v.VersionNumber)
                .ToListAsync(cancellationToken);
        }

        public async Task<MappingVersion?> GetByIdAsync(
            Guid organizationId,
            Guid versionId,
            bool tracking,
            CancellationToken cancellationToken = default)
        {
            var query = _context.MappingVersions.Where(v => v.Id == versionId && v.OrganizationId == organizationId);
            return tracking
                ? await query.FirstOrDefaultAsync(cancellationToken)
                : await query.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<int> GetLastVersionNumberAsync(
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.MappingVersions
                .Where(v => v.DataSourceId == dataSourceId)
                .Select(v => (int?)v.VersionNumber)
                .MaxAsync(cancellationToken) ?? 0;
        }

        public void Add(MappingVersion version)
        {
            _context.MappingVersions.Add(version);
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Database.BeginTransactionAsync(cancellationToken);
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
