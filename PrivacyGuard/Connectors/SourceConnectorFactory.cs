using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    public sealed class SourceConnectorFactory : ISourceConnectorFactory
    {
        private readonly Dictionary<DataSourceDbType, ISourceConnector> _connectors;

        public SourceConnectorFactory(IEnumerable<ISourceConnector> connectors)
        {
            _connectors = connectors.ToDictionary(c => c.DbType);
        }

        public bool Supports(DataSourceDbType dbType) => _connectors.ContainsKey(dbType);

        public ISourceConnector Get(DataSourceDbType dbType) =>
            _connectors.TryGetValue(dbType, out var connector)
                ? connector
                : throw new ArgumentException($"Database type '{dbType}' is not supported for direct connections.");
    }
}
