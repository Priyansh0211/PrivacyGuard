using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public sealed class ProviderCredentialRepository : IProviderCredentialRepository
    {
        private readonly ApplicationDbContext _context;

        public ProviderCredentialRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task AddAsync(ProviderCredential credential, CancellationToken cancellationToken)
        {
            _context.ProviderCredentials.Add(credential);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public Task<List<ProviderCredential>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
            _context.ProviderCredentials.AsNoTracking().Include(c => c.DataSource)
                .Where(c => c.OrganizationId == organizationId)
                .OrderByDescending(c => c.CreatedAtUtc).ToListAsync(cancellationToken);

        public Task<List<ProviderCredential>> ListByDataSourceAsync(Guid dataSourceId, Guid organizationId, CancellationToken cancellationToken) =>
            _context.ProviderCredentials.AsNoTracking()
                .Where(c => c.DataSourceId == dataSourceId && c.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);

        public Task<ProviderCredential?> GetByIdAsync(Guid id, Guid organizationId, CancellationToken cancellationToken) =>
            _context.ProviderCredentials.FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == organizationId, cancellationToken);

        public Task<ProviderCredential?> GetByKeyIdAsync(string keyId, CancellationToken cancellationToken) =>
            _context.ProviderCredentials.Include(c => c.DataSource).FirstOrDefaultAsync(c => c.KeyId == keyId, cancellationToken);

        public Task SaveChangesAsync(CancellationToken cancellationToken) => _context.SaveChangesAsync(cancellationToken);

        public Task<bool> IsOrganizationActiveAsync(Guid organizationId, CancellationToken cancellationToken) =>
            _context.Organizations.AnyAsync(o => o.OrganizationId == organizationId && o.IsActive, cancellationToken);

        public Task<bool> OrgUnitExistsAsync(Guid orgUnitId, Guid organizationId, CancellationToken cancellationToken) =>
            _context.OrgUnits.AnyAsync(o => o.Id == orgUnitId && o.OrganizationId == organizationId && o.IsActive, cancellationToken);

        // Plain SQL on purpose: a normal SaveChanges would write one audit row for every webhook call.
        public Task TouchLastUsedAsync(Guid id, DateTime usedAtUtc, CancellationToken cancellationToken) =>
            _context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE ProviderCredentials SET LastUsedAtUtc = {usedAtUtc} WHERE Id = {id}", cancellationToken);
    }
}
