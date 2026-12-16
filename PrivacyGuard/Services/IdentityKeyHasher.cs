using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Secret: ConnectorSecurity:IdentityHmacSecret. Without it the app does not start, except in Development,
    /// where the old built-in default is kept so existing local data still matches (with a warning).
    /// Changing the secret changes every hash: run the one-time rehash (ConnectorSecurity:RehashIdentityKeysOnStartup).
    /// </summary>
    public sealed class IdentityKeyHasher : IIdentityKeyHasher
    {
        public const string SecretConfigKey = "ConnectorSecurity:IdentityHmacSecret";

        // The value the code used before this fix. Kept only so Development data keeps matching.
        private const string LegacyDefaultSecret = "Kavach-Default-Identity-Hmac-Key-Change-In-Production";
        private const int RecommendedMinLength = 32;

        private readonly byte[] _keyBytes;

        public bool UsingLegacyDefaultSecret { get; }

        public IdentityKeyHasher(IConfiguration configuration, IHostEnvironment environment, ILogger<IdentityKeyHasher> logger)
        {
            var secret = configuration[SecretConfigKey];

            if (string.IsNullOrWhiteSpace(secret))
            {
                if (!environment.IsDevelopment())
                {
                    throw new InvalidOperationException(
                        $"'{SecretConfigKey}' is not configured. Set a long random secret (at least {RecommendedMinLength} characters) " +
                        "in appsettings, user secrets or an environment variable. If identity links already exist, also set " +
                        "'ConnectorSecurity:RehashIdentityKeysOnStartup' to true for one start.");
                }

                logger.LogWarning(
                    "'{ConfigKey}' is not configured; using the old built-in default (Development only). Production will not start without it.",
                    SecretConfigKey);
                secret = LegacyDefaultSecret;
                UsingLegacyDefaultSecret = true;
            }
            else if (secret.Length < RecommendedMinLength)
            {
                logger.LogWarning("'{ConfigKey}' is shorter than {Length} characters. Use a longer random secret.",
                    SecretConfigKey, RecommendedMinLength);
            }

            _keyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        }

        public string ComputeHash(Guid organizationId, Guid dataSourceId, string externalKey)
        {
            var normalizedKey = externalKey.Trim().ToUpperInvariant();
            var payload = $"{organizationId:D}:{dataSourceId:D}:{normalizedKey}";
            using var hmac = new HMACSHA256(_keyBytes);
            var hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return Convert.ToHexString(hashBytes).ToLowerInvariant();
        }
    }
}
