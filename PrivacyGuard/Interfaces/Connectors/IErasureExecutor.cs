using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Connectors
{
    /// <summary>
    /// Runs the erasure for one principal on one external source: mask or delete the mapped columns, in chunks,
    /// then count again to verify. One implementation per database engine (Step 7).
    /// </summary>
    public interface IErasureExecutor
    {
        DataSourceDbType DbType { get; }

        /// <summary>
        /// Throws PermanentErasureException for setup problems found before any change (missing column,
        /// unsupported type...), LeaseLostException when the heartbeat says stop, or the driver's own exception.
        /// </summary>
        Task<ErasureExecutionResult> ExecuteAsync(
            string connectionString,
            IReadOnlyList<SchemaFieldMapping> mappings,
            IReadOnlyList<string> lookupValues,
            int chunkSize,
            int commandTimeoutSeconds,
            Func<CancellationToken, Task<bool>> heartbeat,
            CancellationToken ct);

        /// <summary>Turns this engine's driver exception into a safe message; null when it is not one.</summary>
        ErasureFailureInfo? Classify(Exception exception);
    }
}
