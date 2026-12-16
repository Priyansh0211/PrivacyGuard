using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IUserDashboardService
    {
        Task<UserDashboardDto> GetUserSummaryAsync(Guid organizationId, Guid userId, string userRole);
    }
}
