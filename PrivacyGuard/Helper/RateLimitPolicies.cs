using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// Bina login wale endpoints par request ki ginti ki seema (har IP address ki alag ginti).
    /// Auth: login, OTP, password reset — password ya OTP andaaze se todne (brute force) se bachaav.
    /// Webhook: bahar ke system se aane wale batch — ek bhejne wala Kavach ko request se bhar na de.
    /// Seema paar hone par 429 aur "Retry-After" header. Ginti appsettings ke "RateLimiting" se badal sakte hain.
    /// </summary>
    public static class RateLimitPolicies
    {
        public const string Auth = "AuthBruteForcePolicy";
        public const string Webhook = "IngestionWebhookPolicy";

        public static IServiceCollection AddKavachRateLimits(this IServiceCollection services, IConfiguration configuration)
        {
            var authLimit = Math.Max(1, configuration.GetValue("RateLimiting:Auth:PermitLimit", 20));
            var authWindow = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("RateLimiting:Auth:WindowSeconds", 60)));
            var hookLimit = Math.Max(1, configuration.GetValue("RateLimiting:Webhook:PermitLimit", 300));
            var hookWindow = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("RateLimiting:Webhook:WindowSeconds", 60)));

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.AddPolicy(Auth, context => RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(context),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = authLimit, Window = authWindow, QueueLimit = 0 }));

                options.AddPolicy(Webhook, context => RateLimitPartition.GetFixedWindowLimiter(
                    ClientIp(context),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = hookLimit, Window = hookWindow, QueueLimit = 0 }));

                options.OnRejected = async (rejected, cancellationToken) =>
                {
                    var http = rejected.HttpContext;
                    var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                        ? (int)Math.Ceiling(wait.TotalSeconds)
                        : 60;
                    http.Response.Headers.RetryAfter = retryAfter.ToString();
                    http.Response.ContentType = "application/json";

                    http.RequestServices.GetService<ILoggerFactory>()?
                        .CreateLogger(typeof(RateLimitPolicies))
                        .LogWarning("Rate limit hit: {Path} from {Ip}", http.Request.Path, ClientIp(http));

                    await http.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        success = false,
                        message = $"Too many requests. Try again in {retryAfter} seconds."
                    }), cancellationToken);
                };
            });

            return services;
        }

        private static string ClientIp(HttpContext context) =>
            context.Connection.RemoteIpAddress?.ToString() ?? IPAddress.None.ToString();
    }
}
