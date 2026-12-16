using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    public sealed class ErasureExecutorFactory : IErasureExecutorFactory
    {
        private readonly Dictionary<DataSourceDbType, IErasureExecutor> _executors;

        public ErasureExecutorFactory(IEnumerable<IErasureExecutor> executors)
        {
            _executors = executors.ToDictionary(e => e.DbType);
        }

        public IErasureExecutor? TryGet(DataSourceDbType dbType) =>
            _executors.TryGetValue(dbType, out var executor) ? executor : null;
    }
}
