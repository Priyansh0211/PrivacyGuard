using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Step 8: finds a principal's key (student id, UHID...) in each external source, by matching the
    /// principal's e-mail and phone against the columns the DPO approved as Email/Phone. Matching happens in
    /// the source database; only the key column is read back. Nothing is linked until a person confirms.
    /// </summary>
    public interface IIdentityLinkingService
    {
        /// <summary>All active external sources of the organization, or only one when dataSourceId is given.</summary>
        Task<IdentityDiscoveryResponse> DiscoverAsync(
            Guid organizationId, Guid dataPrincipalId, Guid? dataSourceId, CancellationToken cancellationToken = default);

        /// <summary>One source. Used by the erasure dry run before it trusts "no identity link".</summary>
        Task<IdentitySourceResult> DiscoverForSourceAsync(
            Guid organizationId, DataPrincipal principal, DataSourceConfig dataSource, CancellationToken cancellationToken = default);

        /// <summary>Links the candidate's key to the principal (same rules as a manual link).</summary>
        Task<PrincipalIdentityMapResponse> ConfirmAsync(
            Guid organizationId, ConfirmIdentityLinkRequest request, CancellationToken cancellationToken = default);
    }
}
