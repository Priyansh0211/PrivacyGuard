using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using MimeKit;
using PrivacyGuard.Interfaces.Services;
using System.Threading.Tasks;

namespace PrivacyGuard.Services
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _configuration;

        public EmailService(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task SendRegistrationOtpEmailAsync(string toEmail, string otp)
        {
            await SendBrandedOtpEmailAsync(
                toEmail: toEmail,
                otp: otp,
                subject: "Verify Your Kavach Registration",
                subtitle: "Registration Verification Code",
                introText: "Hello, use the One-Time Password (OTP) below to verify your email and complete your organization registration:",
                validityText: "5 minutes",
                ignoreText: "If you did not request this registration code, please ignore this email.");
        }

        public async Task SendPasswordResetOtpEmailAsync(string toEmail, string otp)
        {
            await SendBrandedOtpEmailAsync(
                toEmail: toEmail,
                otp: otp,
                subject: "Reset Your Kavach Password - OTP",
                subtitle: "Password Reset Verification Code",
                introText: "Hello, use the One-Time Password (OTP) below to reset your account password:",
                validityText: "10 minutes",
                ignoreText: "If you did not request a password reset, please ignore this email—your password will remain unchanged.");
        }

        public async Task SendNotificationEmailAsync(
            string toEmail, string subject, string heading, string message, CancellationToken cancellationToken = default)
        {
            // Everything that comes from outside the template is encoded: names and notes are typed by people.
            var safeHeading = System.Net.WebUtility.HtmlEncode(heading);
            var safeMessage = System.Net.WebUtility.HtmlEncode(message);

            var html = $@"
<!DOCTYPE html>
<html>
<head>
  <meta charset='UTF-8'>
  <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin:0; padding:28px 14px; background-color:#eef2ff; font-family:Segoe UI, Arial, sans-serif; color:#0f172a;'>
  <div style='max-width:520px; margin:0 auto; background-color:#ffffff; border:1px solid #e2e8f0; border-radius:16px; overflow:hidden;'>
    <div style='padding:20px 24px; background:linear-gradient(135deg, #eef2ff 0%, #f8fafc 100%); border-bottom:1px solid #e2e8f0;'>
      <div style='display:inline-block; background-color:#e0e7ff; color:#3730a3; font-size:11px; font-weight:700; letter-spacing:0.6px; padding:4px 10px; border-radius:999px; margin-bottom:10px;'>
        DPDP COMPLIANCE WORKSPACE
      </div>
      <h2 style='margin:0; font-size:20px; font-weight:700; color:#0f172a;'>{safeHeading}</h2>
    </div>
    <div style='padding:24px;'>
      <p style='margin:0 0 14px; font-size:14px; line-height:1.6; color:#334155;'>{safeMessage}</p>
      <p style='margin:0; font-size:12px; line-height:1.5; color:#64748b;'>Sign in to Kavach to review and act on this.</p>
    </div>
    <div style='padding:14px 24px; background-color:#f8fafc; border-top:1px solid #e2e8f0; font-size:11px; color:#64748b; text-align:center;'>
      Kavach • PrivacyGuard Security &bull; Built for DPDP Compliance
    </div>
  </div>
</body>
</html>";

            var smtpHost = _configuration["EmailSettings:SmtpHost"]!;
            var smtpPort = int.Parse(_configuration["EmailSettings:SmtpPort"] ?? "587");
            var senderEmail = _configuration["EmailSettings:SenderEmail"]!;
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Kavach";
            var appPassword = _configuration["EmailSettings:AppPassword"]!;

            var email = new MimeMessage();
            email.From.Add(new MailboxAddress(senderName, senderEmail));
            email.To.Add(MailboxAddress.Parse(toEmail));
            email.Subject = subject;
            email.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();

            using var smtp = new SmtpClient();
            await smtp.ConnectAsync(smtpHost, smtpPort, SecureSocketOptions.StartTls, cancellationToken);
            await smtp.AuthenticateAsync(senderEmail, appPassword, cancellationToken);
            await smtp.SendAsync(email, cancellationToken);
            await smtp.DisconnectAsync(true, cancellationToken);
        }

        private async Task SendBrandedOtpEmailAsync(
            string toEmail,
            string otp,
            string subject,
            string subtitle,
            string introText,
            string validityText,
            string ignoreText)
        {
            var smtpHost = _configuration["EmailSettings:SmtpHost"]!;
            var smtpPort = int.Parse(_configuration["EmailSettings:SmtpPort"] ?? "587");
            var senderEmail = _configuration["EmailSettings:SenderEmail"]!;
            var senderName = _configuration["EmailSettings:SenderName"] ?? "Kavach";
            var appPassword = _configuration["EmailSettings:AppPassword"]!;

            var email = new MimeMessage();
            email.From.Add(new MailboxAddress(senderName, senderEmail));
            email.To.Add(MailboxAddress.Parse(toEmail));
            email.Subject = subject;

            email.Body = new BodyBuilder
            {
                HtmlBody = $@"
<!DOCTYPE html>
<html>
<head>
  <meta charset='UTF-8'>
  <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin:0; padding:28px 14px; background-color:#eef2ff; font-family:Segoe UI, Arial, sans-serif; color:#0f172a;'>
  <div style='max-width:520px; margin:0 auto; background-color:#ffffff; border:1px solid #e2e8f0; border-radius:16px; overflow:hidden; box-shadow:0 8px 24px rgba(15,23,42,0.06);'>
    
    <div style='padding:20px 24px; background:linear-gradient(135deg, #eef2ff 0%, #f8fafc 100%); border-bottom:1px solid #e2e8f0;'>
      <div style='display:inline-block; background-color:#e0e7ff; color:#3730a3; font-size:11px; font-weight:700; letter-spacing:0.6px; padding:4px 10px; border-radius:999px; margin-bottom:10px;'>
        DPDP COMPLIANCE WORKSPACE
      </div>
      <h2 style='margin:0; font-size:20px; font-weight:700; color:#0f172a;'>
        Kavach <span style='font-weight:500; color:#64748b; font-size:14px;'>by Inbox Media Pvt Ltd</span>
      </h2>
      <p style='margin:4px 0 0; font-size:13px; color:#475569;'>
        {subtitle}
      </p>
    </div>

    <div style='padding:24px;'>
      <p style='margin:0 0 14px; font-size:14px; line-height:1.6; color:#334155;'>
        {introText}
      </p>

      <div style='margin:18px 0; padding:18px; text-align:center; background-color:#f8fafc; border:1px dashed #93c5fd; border-radius:12px;'>
        <div style='font-size:11px; text-transform:uppercase; letter-spacing:1.2px; color:#64748b; margin-bottom:6px;'>
          Your Verification OTP
        </div>
        <div style='font-size:30px; font-weight:800; letter-spacing:8px; color:#1d4ed8; font-family:Consolas, monospace;'>
          {otp}
        </div>
      </div>

      <p style='margin:0 0 10px; font-size:13px; color:#334155;'>
        This code is valid for <strong style='color:#0f172a;'>{validityText}</strong>.
      </p>
      <p style='margin:0; font-size:12px; line-height:1.5; color:#64748b;'>
        {ignoreText}
      </p>
    </div>

    <div style='padding:14px 24px; background-color:#f8fafc; border-top:1px solid #e2e8f0; font-size:11px; color:#64748b; text-align:center;'>
      Kavach • PrivacyGuard Security &bull; Built for DPDP Compliance
    </div>
  </div>
</body>
</html>"
            }.ToMessageBody();
            try
            {
                using var smtp = new SmtpClient();
                await smtp.ConnectAsync(smtpHost, smtpPort, SecureSocketOptions.StartTls);
                await smtp.AuthenticateAsync(senderEmail, appPassword);
                await smtp.SendAsync(email);
                await smtp.DisconnectAsync(true);
            }
            catch (SmtpCommandException ex) when (ex.Message.Contains("5.4.5"))
            {
                
                Console.WriteLine($"[DEV FALLBACK - SMTP LIMIT] To: {toEmail} | OTP: {otp}");
            }
        }
    }
}