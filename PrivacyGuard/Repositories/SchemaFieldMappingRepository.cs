using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class SchemaFieldMappingRepository : ISchemaFieldMappingRepository
    {
        private readonly ApplicationDbContext _context;

        public SchemaFieldMappingRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<SchemaFieldMapping>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            bool includeInactive = false,
            CancellationToken cancellationToken = default)
        {
            var query = _context.SchemaFieldMappings
                .AsNoTracking()
                .Where(m => m.DataSourceId == dataSourceId && m.OrganizationId == organizationId);

            if (!includeInactive)
            {
                query = query.Where(m => m.IsActive);
            }

            return await query
                .OrderBy(m => m.SchemaName)
                .ThenBy(m => m.TableName)
                .ThenBy(m => m.ColumnName)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<SchemaFieldMapping>> GetByDataInventoryAsync(
            Guid dataInventoryId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaFieldMappings
                .AsNoTracking()
                .Include(m => m.DataSource)
                .Where(m => m.DataInventoryId == dataInventoryId
                            && m.OrganizationId == organizationId
                            && m.IsActive)
                .ToListAsync(cancellationToken);
        }

        public async Task<SchemaFieldMapping?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaFieldMappings
                .FirstOrDefaultAsync(
                    m => m.Id == id && m.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<bool> ExistsColumnMappingAsync(
            Guid dataSourceId,
            string schemaName,
            string tableName,
            string columnName,
            Guid? excludeId = null,
            CancellationToken cancellationToken = default)
        {
            var s = schemaName.Trim().ToLower();
            var t = tableName.Trim().ToLower();
            var c = columnName.Trim().ToLower();

            return await _context.SchemaFieldMappings
                .AnyAsync(m => m.DataSourceId == dataSourceId
                               && (!excludeId.HasValue || m.Id != excludeId.Value)
                               && m.SchemaName.ToLower() == s
                               && m.TableName.ToLower() == t
                               && m.ColumnName.ToLower() == c,
                    cancellationToken);
        }

        public async Task<SchemaFieldMapping?> FindActiveColumnAsync(
            Guid organizationId,
            Guid dataSourceId,
            string schemaName,
            string tableName,
            string columnName,
            CancellationToken cancellationToken = default)
        {
            return await _context.SchemaFieldMappings.FirstOrDefaultAsync(m =>
                m.DataSourceId == dataSourceId && m.OrganizationId == organizationId && m.IsActive
                && m.SchemaName == schemaName && m.TableName == tableName && m.ColumnName == columnName,
                cancellationToken);
        }

        public async Task<SchemaFieldMapping> CreateAsync(
            SchemaFieldMapping entity,
            CancellationToken cancellationToken = default)
        {
            _context.SchemaFieldMappings.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<SchemaFieldMapping> UpdateAsync(
            SchemaFieldMapping entity,
            CancellationToken cancellationToken = default)
        {
            _context.SchemaFieldMappings.Update(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<bool> DeactivateAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _context.SchemaFieldMappings
                .FirstOrDefaultAsync(
                    m => m.Id == id && m.OrganizationId == organizationId && m.IsActive,
                    cancellationToken);

            if (entity == null)
                return false;

            entity.IsActive = false;
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task<List<SchemaFieldMapping>> GetActiveByOrganizationAsync(
            Guid organizationId,
            bool excludeExempt,
            CancellationToken cancellationToken = default)
        {
            var query = _context.SchemaFieldMappings
                .AsNoTracking()
                .Where(m => m.OrganizationId == organizationId && m.IsActive);

            if (excludeExempt)
                query = query.Where(m => !m.IsExemptFromErasure);

            return await query.ToListAsync(cancellationToken);
        }
    }
}