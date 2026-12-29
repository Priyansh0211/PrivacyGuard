using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IAlertFeedRepository
    {
        Task<AlertSectionDto> GetOpenGrievancesAsync(Guid organizationId, int take, BranchScope scope, CancellationToken cancellationToken = default);
        Task<AlertSectionDto> GetOpenBreachesAsync(Guid organizationId, int take, CancellationToken cancellationToken = default);
        Task<AlertSectionDto> GetDpiasAwaitingReviewAsync(Guid organizationId, int take, CancellationToken cancellationToken = default);
    }
}
