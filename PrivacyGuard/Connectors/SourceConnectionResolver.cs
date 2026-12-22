using Microsoft.AspNetCore.DataProtection;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    public sealed class SourceConnectionResolver : ISourceConnectionResolver
    {
        // Same purpose string as DataSourceService, so the saved logins decrypt here too.
        private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";

        private readonly IDataProtector _protector;
        private readonly ISourceConnectorFactory _connectors;
        private readonly ConnectorNetworkGuard _networkGuard;

        public SourceConnectionResolver(
            IDataProtectionProvider dataProtectionProvider,
            ISourceConnectorFactory connectors,
            ConnectorNetworkGuard networkGuard)
        {
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
            _connectors = connectors;
            _networkGuard = networkGuard;
        }

        public async Task<ResolvedSourceConnection> ResolveDiscoveryAsync(
            DataSourceConfig dataSource,
            string featureName,
            CancellationToken cancellationToken = default)
        {
            if (dataSource.DbType == DataSourceDbType.Internal || !_connectors.Supports(dataSource.DbType))
                throw new InvalidOperationException($"{featureName} cannot be used with '{dataSource.DbType}' sources.");
            if (dataSource.ConnectionMode == ConnectorModes.ApiBridge)
                throw new InvalidOperationException(
                    "This is an API Bridge source: Kavach does not log in to its database. People arrive through its webhook key.");
            if (dataSource.ConnectionMode != ConnectorModes.DirectTls)
                throw new InvalidOperationException($"Connection mode '{dataSource.ConnectionMode}' is not available yet.");

            var protectedConn = dataSource.EncryptedDiscoveryConnStr ?? dataSource.EncryptedExecutionConnStr;
            if (string.IsNullOrWhiteSpace(protectedConn))
                throw new InvalidOperationException("No read-only login is saved for this data source.");

            string connStr;
            try
            {
                connStr = _protector.Unprotect(protectedConn);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                throw new InvalidOperationException(
                    "The saved login can no longer be decrypted. Edit the data source and enter the password again.");
            }

            var connector = _connectors.Get(dataSource.DbType);
            connector.Validate(connStr);
            await _networkGuard.EnsureAllowedAsync(connector.Parse(connStr).Host, cancellationToken);
            return new ResolvedSourceConnection(connector, connStr);
        }
    }
}
