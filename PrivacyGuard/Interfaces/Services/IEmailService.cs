using System.Threading.Tasks;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IEmailService
    {
        Task SendRegistrationOtpEmailAsync(string toEmail, string otp);
        Task SendPasswordResetOtpEmailAsync(string toEmail, string otp);

        /// <summary>A plain branded notification mail (for example "a mapping version waits for your approval").</summary>
        Task SendNotificationEmailAsync(
            string toEmail, string subject, string heading, string message, CancellationToken cancellationToken = default);
    }
}