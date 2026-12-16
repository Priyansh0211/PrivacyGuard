using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class DataSourceRepository : IDataSourceRepository
    {
        private readonly ApplicationDbContext _context;

        public DataSourceRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<DataSourceConfig>> GetAllByOrganizationAsync(
            Guid organizationId,
            Guid? orgUnitId = null,
            CancellationToken cancellationToken = default)
        {
            var query = _context.DataSourceConfigs
                .AsNoTracking()
                .Where(x => x.OrganizationId == organizationId && x.IsActive);

            if (orgUnitId.HasValue)
            {
                query = query.Where(x => x.OrgUnitId == orgUnitId.Value);
            }

            return await query
                .OrderBy(x => x.SourceName)
                .ToListAsync(cancellationToken);
        }

        public async Task<DataSourceConfig?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.DataSourceConfigs
                .Include(x => x.FieldMappings)
                .FirstOrDefaultAsync(
                    x => x.Id == id && x.OrganizationId == organizationId && x.IsActive,
                    cancellationToken);
        }

        public async Task<DataSourceConfig?> FindActiveAsync(
            Guid id,
            Guid organizationId,
            bool tracking = true,
            CancellationToken cancellationToken = default)
        {
            var query = _context.DataSourceConfigs
                .Where(x => x.Id == id && x.OrganizationId == organizationId && x.IsActive);

            return tracking
                ? await query.FirstOrDefaultAsync(cancellationToken)
                : await query.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<DataSourceConfig?> GetByNameAsync(
            string sourceName,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var normalized = sourceName.Trim().ToLower();

            return await _context.DataSourceConfigs
                .FirstOrDefaultAsync(
                    x => x.OrganizationId == organizationId
                         && x.IsActive
                         && x.SourceName.ToLower() == normalized,
                    cancellationToken);
        }

        public async Task<DataSourceConfig> CreateAsync(
            DataSourceConfig entity,
            CancellationToken cancellationToken = default)
        {
            _context.DataSourceConfigs.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<DataSourceConfig> UpdateAsync(
            DataSourceConfig entity,
            CancellationToken cancellationToken = default)
        {
            entity.UpdatedAtUtc = DateTime.UtcNow;
            _context.DataSourceConfigs.Update(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _context.DataSourceConfigs
                .FirstOrDefaultAsync(
                    x => x.Id == id && x.OrganizationId == organizationId && x.IsActive,
                    cancellationToken);

            if (entity == null)
                return false;

            entity.IsActive = false;
            entity.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}