using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    /// <summary>Where a source lives and how to log in. Built from the Add data source form.</summary>
    public sealed record ConnectionDetails(
        string Host,
        int Port,
        string DatabaseName,
        string Username,
        string Password,
        bool TrustServerCertificate);

    /// <summary>Result of a successful connection test.</summary>
    public sealed record SourceTestResult(
        string ServerVersion,
        bool? LoginCanWrite);

    /// <summary>One column read from the source's metadata (no row data).</summary>
    public sealed record SourceColumn(
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        bool IsNullable);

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

        /// <summary>Turns a driver exception into a message that is safe to show (no host, user or SQL text).</summary>
        string DescribeFailure(Exception exception);
    }

    public interface ISourceConnectorFactory
    {
        bool Supports(DataSourceDbType dbType);

        ISourceConnector Get(DataSourceDbType dbType);
    }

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

    internal static class ConnectorText
    {
        public static string Str(object? value) => value is null or DBNull ? string.Empty : Convert.ToString(value) ?? string.Empty;

        public static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        public static string ShortVersion(string version)
        {
            var firstLine = version.Split('\n')[0].Trim();
            return firstLine.Length > 100 ? firstLine[..100] : firstLine;
        }
    }
}
