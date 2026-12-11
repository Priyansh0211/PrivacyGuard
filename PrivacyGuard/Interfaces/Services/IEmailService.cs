using System.Threading.Tasks;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IEmailService
    {
        Task SendRegistrationOtpEmailAsync(string toEmail, string otp);
        Task SendPasswordResetOtpEmailAsync(string toEmail, string otp);
    }
}