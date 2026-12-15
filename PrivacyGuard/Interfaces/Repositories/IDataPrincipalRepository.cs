using System.Threading.Tasks;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IDataPrincipalRepository
    {
        Task<DataPrincipal> AddDataPrincipalAsync(DataPrincipal dataPrincipal);
        Task SaveChangesAsync();

        Task<DataPrincipal?> Get360ViewEntityAsync(Guid dataPrincipalId, Guid organizationId);

        /// <summary>The principal with its identifiers only, read-only (identity linking, Step 8).</summary>
        Task<DataPrincipal?> GetWithIdentifiersAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default);
        Task<(List<DataPrincipal> Principals, int TotalCount)> GetPaginatedDataPrincipalsAsync(
            Guid organizationId, string search, string classType, int page, int pageSize,
            HashSet<Guid>? allowedUnitIds = null);
        Task<int> GetTotalPrincipalsCountAsync(Guid organizationId, Guid? orgUnitId = null, HashSet<Guid>? allowedUnitIds = null);
        Task AddBulkDataPrincipalsAsync(List<DataPrincipal> dataPrincipals);

        // Org ka "DataPrincipal" role (naye principal ko yahi role milega)
        Task<Guid?> GetDataPrincipalRoleIdAsync(Guid organizationId);

        Task<bool> ExistsAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default);

        /// <summary>Tracked principal, for updates saved with SaveChangesAsync(cancellationToken).</summary>
        Task<DataPrincipal?> GetForUpdateAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default);

        /// <summary>The principal's own legal hold flag (false when not found).</summary>
        Task<bool> IsFlaggedOnLegalHoldAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default);

        Task SaveChangesAsync(CancellationToken cancellationToken);

        /// <summary>Tracked principal with its identifiers (the internal erasure anonymizes both).</summary>
        Task<DataPrincipal?> GetForUpdateWithIdentifiersAsync(Guid dataPrincipalId, Guid organizationId, CancellationToken cancellationToken = default);

        /// <summary>Reads the database again: anonymized, no password, inactive.</summary>
        Task<bool> IsAnonymizedAsync(Guid dataPrincipalId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Step 10: principals that are anonymized in Kavach and still linked to an external source, with no
        /// erasure or retention-sweep job created since they were anonymized. Oldest first, at most take.
        /// </summary>
        Task<List<PrincipalRef>> GetAnonymizedNeedingExternalSweepAsync(
            Guid? organizationId, int take, CancellationToken cancellationToken = default);
    }
}