using System.Net;
using System.Net.Sockets;

namespace PrivacyGuard.Connectors
{
    /// <summary>
    /// Stops Kavach from being pointed at its own network (SSRF). In production a direct
    /// connection may only go to a public address. Resolving the name here (instead of only
    /// checking IP literals) also blocks host names that point at private addresses.
    ///
    /// Set "Connectors:AllowPrivateNetworkTargets": true only in Development, or when Kavach
    /// is installed inside the customer's own network / VPN.
    /// </summary>
    public sealed class ConnectorNetworkGuard
    {
        private readonly bool _allowPrivateTargets;

        public ConnectorNetworkGuard(IConfiguration configuration)
        {
            _allowPrivateTargets = configuration.GetValue<bool?>("Connectors:AllowPrivateNetworkTargets") ?? false;
        }

        public bool AllowsPrivateTargets => _allowPrivateTargets;

        public async Task EnsureAllowedAsync(string host, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException("Host is required.");

            if (host.Length > 255 || host.Any(c => char.IsWhiteSpace(c) || c is ';' or '/' or '\\' or '"' or '\''))
                throw new ArgumentException("Host contains characters that are not allowed.");

            if (_allowPrivateTargets)
                return;

            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Target host address is not permitted.");

            IPAddress[] addresses;
            if (IPAddress.TryParse(host, out var literal))
            {
                addresses = new[] { literal };
            }
            else
            {
                try
                {
                    addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
                }
                catch (SocketException)
                {
                    throw new ArgumentException("Host name could not be resolved from Kavach.");
                }
            }

            if (addresses.Length == 0 || addresses.Any(IsPrivateOrLocal))
                throw new ArgumentException("Target host address is not permitted.");
        }

        public static bool IsPrivateOrLocal(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
                return true;

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var b6 = ip.GetAddressBytes();
                // fc00::/7 unique local
                return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b6[0] & 0xFE) == 0xFC;
            }

            var b = ip.GetAddressBytes();
            return b[0] == 10                                   // 10.0.0.0/8
                || b[0] == 127                                  // 127.0.0.0/8
                || b[0] == 0                                    // 0.0.0.0/8
                || (b[0] == 169 && b[1] == 254)                 // 169.254.0.0/16 (cloud metadata)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)    // 172.16.0.0/12
                || (b[0] == 192 && b[1] == 168)                 // 192.168.0.0/16
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);  // 100.64.0.0/10 (CGNAT)
        }
    }
}
