using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Connectors
{
    public interface ISourceConnectorFactory
    {
        bool Supports(DataSourceDbType dbType);

        ISourceConnector Get(DataSourceDbType dbType);
    }
}
