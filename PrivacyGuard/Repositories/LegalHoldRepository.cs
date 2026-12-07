using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class LegalHoldRepository : ILegalHoldRepository
    {
        private readonly ApplicationDbContext _context;

        public LegalHoldRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<LegalHoldRecord>> GetActiveByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.LegalHoldRecords
                .AsNoTracking()
                .Where(h => h.DataPrincipalId == dataPrincipalId
                            && h.OrganizationId == organizationId
                            && h.IsActive)
                .OrderByDescending(h => h.PlacedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<LegalHoldRecord>> GetAllByOrganizationAsync(
            Guid organizationId,
            bool activeOnly = true,
            CancellationToken cancellationToken = default)
        {
            var query = _context.LegalHoldRecords
                .AsNoTracking()
                .Where(h => h.OrganizationId == organizationId);

            if (activeOnly)
            {
                query = query.Where(h => h.IsActive);
            }

            return await query
                .OrderByDescending(h => h.PlacedAtUtc)
                .ToListAsync(cancellationToken);
        }

        public async Task<LegalHoldRecord?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _context.LegalHoldRecords
                .FirstOrDefaultAsync(
                    h => h.Id == id && h.OrganizationId == organizationId,
                    cancellationToken);
        }

        public async Task<bool> HasActiveHoldAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            Guid? dataSourceId = null,
            CancellationToken cancellationToken = default)
        {
            return await _context.LegalHoldRecords
                .AsNoTracking()
                .AnyAsync(h => h.DataPrincipalId == dataPrincipalId
                               && h.OrganizationId == organizationId
                               && h.IsActive
                               && (h.DataSourceId == null || (dataSourceId.HasValue && h.DataSourceId == dataSourceId.Value)),
                    cancellationToken);
        }

        public async Task<LegalHoldRecord> CreateAsync(
            LegalHoldRecord entity,
            CancellationToken cancellationToken = default)
        {
            _context.LegalHoldRecords.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }

        public async Task<LegalHoldRecord> UpdateAsync(
            LegalHoldRecord entity,
            CancellationToken cancellationToken = default)
        {
            _context.LegalHoldRecords.Update(entity);
            await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }
    }
}