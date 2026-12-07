using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ITenantService
    {
        Task<(bool IsSuccess, Guid? OrganizationId, Guid? AdminId, string ErrorMessage)> RegisterTenantAsync(RegisterTenantDto request);

        Task<(bool IsSuccess, string Token, string ErrorMessage)> LoginAsync(LoginDto request, string? loginIp);

        Task<List<RoleDropdownDto>> GetRolesForDropdownAsync(Guid organizationId);
        Task<(bool IsSuccess, string Message)> InitiateLoginOtpAsync(LoginDto request);
        Task<(bool IsSuccess, string Token, string ErrorMessage)> VerifyOtpAndLoginAsync(VerifyOtpDto request, string? loginIp);

        Task<(bool IsSuccess, string Message)> SendForgotPasswordOtpAsync(ForgotPasswordDto request);
        Task<(bool IsSuccess, string Message)> ResetPasswordAsync(ResetPasswordDto request, string? clientIp);
    }

}
