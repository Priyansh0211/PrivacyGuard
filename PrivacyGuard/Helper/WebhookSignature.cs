using System.Security.Cryptography;
using System.Text;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// One signing rule for every signed HTTP call between Kavach and a source system, both directions:
    /// X-Kavach-Signature = "sha256=" + hex(HMAC-SHA256(secret, "&lt;X-Kavach-Timestamp&gt;." + raw body bytes)).
    /// The time is inside the signature, so an old request cannot be sent again (replay).
    /// </summary>
    public static class WebhookSignature
    {
        public const string TimestampHeader = "X-Kavach-Timestamp";
        public const string SignatureHeader = "X-Kavach-Signature";

        public static string Sign(byte[] secret, string timestamp, byte[] body) =>
            "sha256=" + Convert.ToHexString(HMACSHA256.HashData(secret, Signed(timestamp, body))).ToLowerInvariant();

        public static bool Verify(byte[] secret, string timestamp, byte[] body, string? headerValue)
        {
            if (string.IsNullOrWhiteSpace(headerValue)) return false;
            var hex = headerValue.Trim();
            if (hex.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(7);

            byte[] provided;
            try { provided = Convert.FromHexString(hex); }
            catch (FormatException) { return false; }

            var expected = HMACSHA256.HashData(secret, Signed(timestamp, body));
            return CryptographicOperations.FixedTimeEquals(expected, provided);
        }

        /// <summary>True when the header is Unix seconds within maxSkewSeconds of now (either side).</summary>
        public static bool IsFresh(string? timestamp, int maxSkewSeconds, out bool wellFormed)
        {
            wellFormed = long.TryParse(timestamp?.Trim(), out var unixSeconds);
            if (!wellFormed) return false;
            return Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unixSeconds) <= Math.Max(30, maxSkewSeconds);
        }

        public static string Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        private static byte[] Signed(string timestamp, byte[] body)
        {
            var prefix = Encoding.UTF8.GetBytes(timestamp.Trim() + ".");
            var signed = new byte[prefix.Length + body.Length];
            Buffer.BlockCopy(prefix, 0, signed, 0, prefix.Length);
            Buffer.BlockCopy(body, 0, signed, prefix.Length, body.Length);
            return signed;
        }
    }
}
