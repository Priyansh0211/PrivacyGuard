using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Repositories
{
    /// <summary>Upserts validated rows into DataPrincipals / PrincipalIdentifiers / PrincipalIdentityMaps (main database) in one transaction.</summary>
    public interface IIngestionMergeRepository
    {
        /// <summary>
        /// dataSourceId: the source the rows came from. With it, keys are matched and linked per source
        /// (PrincipalIdentityMap). Without it (webhook not tied to a source yet) only e-mail / mobile are used.
        /// </summary>
        Task<IngestionMergeResult> MergeAsync(Guid organizationId, Guid? orgUnitId, Guid? dataSourceId, List<CleanRow> rows,
            CancellationToken cancellationToken);
    }
}
