using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ITenantService
    {
        Task<(bool IsSuccess, Guid? OrganizationId, Guid? AdminId, string ErrorMessage)> RegisterTenantAsync(RegisterTenantDto request);
        Task<(bool IsSuccess, string Message)> InitiateTenantRegistrationOtpAsync(RegisterTenantDto request);
        Task<(bool IsSuccess, Guid? OrganizationId, Guid? AdminId, string ErrorMessage)> VerifyTenantRegistrationOtpAsync(VerifyOtpDto request);

        Task<(bool IsSuccess, string Token, string ErrorMessage)> LoginAsync(LoginDto request, string? loginIp);

        Task<List<RoleDropdownDto>> GetRolesForDropdownAsync(Guid organizationId);

        Task<(bool IsSuccess, string Message)> SendForgotPasswordOtpAsync(ForgotPasswordDto request);
        Task<(bool IsSuccess, string Message)> ResetPasswordAsync(ResetPasswordDto request, string? clientIp);
    }

}
