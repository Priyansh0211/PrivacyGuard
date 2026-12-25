using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Connectors
{
    /// <summary>
    /// One implementation per database engine. Everything engine-specific (connection string
    /// format, TLS rules, metadata queries, error codes) stays inside the connector, so the
    /// services above it never touch SqlConnection / MySqlConnection / NpgsqlConnection directly.
    /// Later, the on-prem agent will run these same connectors on the customer's side.
    /// </summary>
    public interface ISourceConnector
    {
        DataSourceDbType DbType { get; }

        int DefaultPort { get; }

        /// <summary>
        /// The database every login can open to look around the server (master / information_schema / postgres).
        /// Used only to list the server's databases.
        /// </summary>
        string ServerDefaultDatabase { get; }

        /// <summary>
        /// Step 8: the user databases on this server that this login may open (system databases left out), by name.
        /// Metadata only. connectionString points at <see cref="ServerDefaultDatabase"/>.
        /// </summary>
        Task<List<string>> ListDatabasesAsync(string connectionString, CancellationToken cancellationToken);

        /// <summary>Builds a connection string with TLS forced on.</summary>
        string BuildConnectionString(ConnectionDetails details);

        /// <summary>Reads a stored connection string back into its parts (used for edits and host checks).</summary>
        ConnectionDetails Parse(string connectionString);

        /// <summary>Throws ArgumentException when the string breaks the security policy (no TLS, file access, etc.).</summary>
        void Validate(string connectionString);

        Task<SourceTestResult> TestAsync(string connectionString, CancellationToken cancellationToken);

        Task<List<SourceColumn>> GetColumnsAsync(
            string connectionString,
            string? schemaFilter,
            string? tableFilter,
            CancellationToken cancellationToken);

        /// <summary>Tables and views, metadata only.</summary>
        Task<List<SourceTable>> GetTablesAsync(string connectionString, CancellationToken cancellationToken);

        /// <summary>Foreign keys between tables, metadata only.</summary>
        Task<List<SourceForeignKey>> GetForeignKeysAsync(string connectionString, CancellationToken cancellationToken);

        /// <summary>
        /// Reads up to maxRows values of the given columns (Step 3 pattern checks). The caller
        /// keeps the values in memory for one call and stores only match ratios. Column and table
        /// names must come from this source's own metadata; they are quoted here as identifiers.
        /// </summary>
        Task<Dictionary<string, List<string?>>> SampleValuesAsync(
            string connectionString,
            string schemaName,
            string tableName,
            IReadOnlyList<string> columnNames,
            int maxRows,
            CancellationToken cancellationToken);

        /// <summary>
        /// Step 8 (identity linking): distinct values of <paramref name="keyColumn"/> on rows where
        /// <paramref name="matchColumn"/> equals one of <paramref name="values"/> (all parameters, never SQL text).
        /// With ignoreCase the match ignores letter case (used for e-mail). Returns at most maxKeys values,
        /// as text. Only the key is read back, never the matched value or any other column.
        /// </summary>
        Task<List<string>> FindLookupKeysAsync(
            string connectionString,
            string schemaName,
            string tableName,
            string keyColumn,
            string matchColumn,
            IReadOnlyList<object> values,
            bool ignoreCase,
            int maxKeys,
            CancellationToken cancellationToken);

        /// <summary>
        /// Step 9 (DSAR access export): the given columns of the rows whose <paramref name="keyColumn"/> equals one
        /// of <paramref name="keyValues"/>, at most maxRows, values as text (binary is described, not returned).
        /// Read-only. The key value is compared in the key column's own type.
        /// </summary>
        Task<List<Dictionary<string, string?>>> ReadRowsByKeyAsync(
            string connectionString,
            string schemaName,
            string tableName,
            string keyColumn,
            IReadOnlyList<string> columns,
            IReadOnlyList<string> keyValues,
            int maxRows,
            CancellationToken cancellationToken);

        /// <summary>Turns a driver exception into a message that is safe to show (no host, user or SQL text).</summary>
        string DescribeFailure(Exception exception);
    }
}
