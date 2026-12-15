using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Step 6: the erasure safety gate. Before erasure runs on a source's approved mapping version, it checks
    /// (1) the open blocking drift findings stored by the schema sync for that version, and
    /// (2) the live column list of the source, so a table or column dropped since the last sync is also caught.
    /// Only metadata is read; no row values.
    /// </summary>
    public interface IErasureGateService
    {
        /// <summary>
        /// Runs both checks for one source and its approved version. Never throws for a source that cannot be
        /// reached: that becomes a note (or an issue when ErasureGate:RequireLiveCheck is on).
        /// </summary>
        Task<ErasureGateResult> CheckAsync(
            Guid organizationId,
            DataSourceConfig dataSource,
            ApprovedMappingSet approved,
            CancellationToken cancellationToken = default);

        /// <summary>For the UI: whether a source is ready for erasure right now, and the reasons if not.</summary>
        Task<ErasureReadinessResponse> GetReadinessAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default);
    }
}
