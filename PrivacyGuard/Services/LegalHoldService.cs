using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class LegalHoldService : ILegalHoldService
    {
        private readonly ILegalHoldRepository _repository;
        private readonly ApplicationDbContext _context;

        public LegalHoldService(
            ILegalHoldRepository repository,
            ApplicationDbContext context)
        {
            _repository = repository;
            _context = context;
        }

        public async Task<LegalHoldResponse> PlaceHoldAsync(
            Guid organizationId,
            Guid? placedByUserId,
            PlaceLegalHoldRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                throw new ArgumentException("Legal hold reason is required.");

            var principal = await _context.DataPrincipals
                .FirstOrDefaultAsync(p => p.DataPrincipalId == request.DataPrincipalId
                                          && p.OrganizationId == organizationId,
                    cancellationToken)
                ?? throw new KeyNotFoundException("DataPrincipal not found in your organization.");

            if (request.DataSourceId.HasValue)
            {
                var dsExists = await _context.DataSourceConfigs
                    .AsNoTracking()
                    .AnyAsync(d => d.Id == request.DataSourceId.Value
                                   && d.OrganizationId == organizationId
                                   && d.IsActive,
                        cancellationToken);
                if (!dsExists)
                    throw new KeyNotFoundException("Target DataSource not found in your organization.");
            }

            var entity = new LegalHoldRecord
            {
                OrganizationId = organizationId,
                DataPrincipalId = request.DataPrincipalId,
                DataSourceId = request.DataSourceId,
                Reason = request.Reason.Trim(),
                CaseReference = string.IsNullOrWhiteSpace(request.CaseReference)
                    ? null
                    : request.CaseReference.Trim(),
                PlacedByUserId = placedByUserId,
                PlacedAtUtc = DateTime.UtcNow,
                IsActive = true
            };

            var created = await _repository.CreateAsync(entity, cancellationToken);

            // Keep DataPrincipal summary flag synchronized
            if (!principal.IsOnLegalHold)
            {
                principal.IsOnLegalHold = true;
                principal.LegalHoldReason = created.Reason;
                principal.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);
            }

            return MapToResponse(created);
        }

        public async Task<LegalHoldResponse?> ReleaseHoldAsync(
            Guid id,
            Guid organizationId,
            Guid? releasedByUserId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (entity == null)
                return null;

            if (!entity.IsActive)
                return MapToResponse(entity);

            entity.IsActive = false;
            entity.ReleasedByUserId = releasedByUserId;
            entity.ReleasedAtUtc = DateTime.UtcNow;

            var updated = await _repository.UpdateAsync(entity, cancellationToken);

            // Re-evaluate whether any other active hold still applies to this DataPrincipal
            var anyRemainingHold = await _repository.HasActiveHoldAsync(
                entity.DataPrincipalId, organizationId, null, cancellationToken);

            var principal = await _context.DataPrincipals
                .FirstOrDefaultAsync(p => p.DataPrincipalId == entity.DataPrincipalId
                                          && p.OrganizationId == organizationId,
                    cancellationToken);

            if (principal != null && !anyRemainingHold)
            {
                principal.IsOnLegalHold = false;
                principal.LegalHoldReason = null;
                principal.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);
            }

            return MapToResponse(updated);
        }

        public async Task<List<LegalHoldResponse>> GetActiveByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetActiveByPrincipalAsync(
                dataPrincipalId, organizationId, cancellationToken);
            return items.Select(MapToResponse).ToList();
        }

        public async Task<List<LegalHoldResponse>> GetAllByOrganizationAsync(
            Guid organizationId,
            bool activeOnly = true,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetAllByOrganizationAsync(
                organizationId, activeOnly, cancellationToken);
            return items.Select(MapToResponse).ToList();
        }

        public async Task<bool> IsPrincipalOnHoldAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            Guid? dataSourceId = null,
            CancellationToken cancellationToken = default)
        {
            var directFlag = await _context.DataPrincipals
                .AsNoTracking()
                .Where(p => p.DataPrincipalId == dataPrincipalId && p.OrganizationId == organizationId)
                .Select(p => p.IsOnLegalHold)
                .FirstOrDefaultAsync(cancellationToken);

            if (directFlag)
                return true;

            return await _repository.HasActiveHoldAsync(
                dataPrincipalId, organizationId, dataSourceId, cancellationToken);
        }

        private static LegalHoldResponse MapToResponse(LegalHoldRecord h)
        {
            return new LegalHoldResponse(
                h.Id,
                h.OrganizationId,
                h.DataPrincipalId,
                h.DataSourceId,
                h.Reason,
                h.CaseReference,
                h.PlacedByUserId,
                h.PlacedAtUtc,
                h.ReleasedByUserId,
                h.ReleasedAtUtc,
                h.IsActive);
        }
    }
}