using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IAlertFeedService
    {
        // permissions: the caller's permission names (from the token); a section is filled only when allowed.
        Task<AdminAlertFeedDto> GetAdminFeedAsync(Guid organizationId, ISet<string> permissions, int take, BranchScope scope, CancellationToken cancellationToken = default);
    }
}
