using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class PrincipalIdentityMapRepository : IPrincipalIdentityMapRepository
    {
        private readonly ApplicationDbContext _context;

        public PrincipalIdentityMapRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<PrincipalIdentityMap>> GetByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .AsNoTracking()
                .Include(p => p.DataSource)
                .Where(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId)
                .OrderByDescending(p => p.CreatedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<PrincipalIdentityMap>> GetByDataSourceAsync(
            Guid dataSourceId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .AsNoTracking()
                .Where(p => p.DataSourceId == dataSourceId && p.OrganizationId == organizationId)
                .OrderByDescending(p => p.CreatedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<PrincipalIdentityMap?> GetByExternalKeyHashAsync(
            Guid dataSourceId,
            Guid organizationId,
            string externalKeyHmacHash,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.DataSourceId == dataSourceId
                         && p.OrganizationId == organizationId
                         && p.ExternalKeyHmacHash == externalKeyHmacHash,
                    cancellationToken);
        }

        public async Task<PrincipalIdentityMap?> GetByPrincipalAndDataSourceAsync(
            Guid dataPrincipalId,
            Guid dataSourceId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .FirstOrDefaultAsync(
                    p => p.DataPrincipalId == dataPrincipalId
                         && p.DataSourceId == dataSourceId
                         && p.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<PrincipalIdentityMap> CreateAsync(
            PrincipalIdentityMap entity,
            CancellationToken cancellationToken = default)
        {
            _context.PrincipalIdentityMaps.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _context.PrincipalIdentityMaps
                .FirstOrDefaultAsync(
                    p => p.Id == id && p.OrganizationId == organizationId,
                    cancellationToken);

            if (entity == null)
                return false;

            _context.PrincipalIdentityMaps.Remove(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task<List<PrincipalIdentityMap>> GetPageForRehashAsync(
            int skip,
            int take,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .OrderBy(p => p.Id)
                .Skip(skip)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        public void ClearTracking() => _context.ChangeTracker.Clear();

        public async Task<PrincipalIdentityMap?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PrincipalIdentityMaps
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id && p.OrganizationId == organizationId, cancellationToken);
        }
    }
}