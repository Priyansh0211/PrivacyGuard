using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Connectors
{
    /// <summary>
    /// Turns a saved data source into a ready-to-use read-only connection: checks the engine and
    /// connection mode, decrypts the saved login, validates it and runs the network guard.
    /// Used by the inventory scan, column suggestions and schema sync.
    /// </summary>
    public interface ISourceConnectionResolver
    {
        /// <summary>
        /// Throws InvalidOperationException (safe to show) when the source cannot be reached directly:
        /// internal source, unsupported engine or mode, no saved login, or keys that no longer decrypt it.
        /// </summary>
        Task<ResolvedSourceConnection> ResolveDiscoveryAsync(
            DataSourceConfig dataSource,
            string featureName,
            CancellationToken cancellationToken = default);
    }
}
