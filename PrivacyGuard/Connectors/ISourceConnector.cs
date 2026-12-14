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

    /// <summary>A table or view with an approximate row count from the engine's statistics (never COUNT(*)).</summary>
    public sealed record SourceTable(
        string SchemaName,
        string TableName,
        string ObjectType,
        long? ApproxRowCount);

    /// <summary>One column pair of a foreign key: Schema.Table.Column references RefSchema.RefTable.RefColumn.</summary>
    public sealed record SourceForeignKey(
        string SchemaName,
        string TableName,
        string ColumnName,
        string RefSchemaName,
        string RefTableName,
        string RefColumnName);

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
        public static string Str(object? value) =>
            value is null or DBNull ? string.Empty : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>One sampled value as text; long values are cut (pattern checks ignore anything over 100 characters).</summary>
        public static string? SampleText(object? value)
        {
            if (value is null or DBNull or byte[]) return null;
            var s = value is DateTime dt
                ? dt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            return s is { Length: > 101 } ? s[..101] : s;
        }

        public static async Task<Dictionary<string, List<string?>>> ReadSampleAsync(
            System.Data.Common.DbDataReader reader, IReadOnlyList<string> columnNames, CancellationToken cancellationToken)
        {
            var result = columnNames.ToDictionary(c => c, _ => new List<string?>(), StringComparer.OrdinalIgnoreCase);
            while (await reader.ReadAsync(cancellationToken))
            {
                for (var i = 0; i < columnNames.Count; i++)
                {
                    object? value;
                    try
                    {
                        value = reader.GetValue(i);
                    }
                    catch (Exception)
                    {
                        value = null; // a type the driver cannot read as an object (rare); skip it
                    }
                    result[columnNames[i]].Add(SampleText(value));
                }
            }
            return result;
        }

        public static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        public static long? ToRowCount(object? value)
        {
            if (value is null or DBNull) return null;
            var n = Convert.ToDouble(value);
            return n < 0 ? null : (long)n; // PostgreSQL reports -1 for tables never analysed
        }

        public static string ShortVersion(string version)
        {
            var firstLine = version.Split('\n')[0].Trim();
            return firstLine.Length > 100 ? firstLine[..100] : firstLine;
        }
    }
}
