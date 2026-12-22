using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IApiBridgeRequestRepository
    {
        /// <summary>The newest request of a compliance step, or null.</summary>
        Task<ApiBridgeRequest?> GetLatestForStepAsync(Guid stepId, CancellationToken cancellationToken);

        Task<ApiBridgeRequest?> GetByIdAsync(Guid requestId, Guid organizationId, CancellationToken cancellationToken);
        Task AddAsync(ApiBridgeRequest request, CancellationToken cancellationToken);
        Task SaveChangesAsync(CancellationToken cancellationToken);
    }
}
