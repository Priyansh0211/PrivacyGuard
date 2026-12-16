using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Connectors
{
    public interface IErasureExecutorFactory
    {
        /// <summary>The executor for an engine, or null when Kavach cannot erase on that engine yet.</summary>
        IErasureExecutor? TryGet(DataSourceDbType dbType);
    }
}
