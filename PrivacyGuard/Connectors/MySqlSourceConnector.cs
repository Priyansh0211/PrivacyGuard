using MySqlConnector;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;

namespace PrivacyGuard.Connectors
{
    /// <summary>MySQL and MariaDB. In MySQL a "schema" is the database itself.</summary>
    public sealed class MySqlSourceConnector : ISourceConnector
    {
        public DataSourceDbType DbType => DataSourceDbType.MySql;

        public int DefaultPort => 3306;
        public string ServerDefaultDatabase => "information_schema";

        private static readonly HashSet<string> SystemDatabases =
            new(StringComparer.OrdinalIgnoreCase) { "information_schema", "mysql", "performance_schema", "sys" };

        public async Task<List<string>> ListDatabasesAsync(string connectionString, CancellationToken cancellationToken)
        {
            // SHOW DATABASES only lists the databases this user has some privilege on.
            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);
            await using var cmd = new MySqlCommand("SHOW DATABASES;", conn) { CommandTimeout = 30 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            var names = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var name = reader.GetString(0);
                if (!SystemDatabases.Contains(name)) names.Add(name);
            }
            return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }


        public string BuildConnectionString(ConnectionDetails d)
        {
            var builder = new MySqlConnectionStringBuilder
            {
                Server = d.Host,
                Port = (uint)d.Port,
                Database = d.DatabaseName,
                UserID = d.Username,
                Password = d.Password,
                // Required = encrypted but certificate not checked; VerifyFull = encrypted + CA + host name checked.
                SslMode = d.TrustServerCertificate ? MySqlSslMode.Required : MySqlSslMode.VerifyFull,
                AllowLoadLocalInfile = false,
                AllowUserVariables = false,
                PersistSecurityInfo = false,
                ConnectionTimeout = 15,
                DefaultCommandTimeout = 60,
                ApplicationName = "Kavach"
            };
            return builder.ConnectionString;
        }

        public ConnectionDetails Parse(string connectionString)
        {
            var b = new MySqlConnectionStringBuilder(connectionString);
            var host = (b.Server ?? string.Empty).Split(',')[0].Trim();
            return new ConnectionDetails(
                host,
                b.Port == 0 ? DefaultPort : (int)b.Port,
                b.Database ?? string.Empty,
                b.UserID ?? string.Empty,
                b.Password ?? string.Empty,
                b.SslMode == MySqlSslMode.Required);
        }

        public void Validate(string connectionString)
        {
            MySqlConnectionStringBuilder b;
            try
            {
                b = new MySqlConnectionStringBuilder(connectionString);
            }
            catch (Exception)
            {
                throw new ArgumentException("Connection string is not a valid MySQL connection string.");
            }

            if (string.IsNullOrWhiteSpace(b.Server) || string.IsNullOrWhiteSpace(b.Database))
                throw new ArgumentException("Server and database name are required.");
            if (string.IsNullOrWhiteSpace(b.UserID))
                throw new ArgumentException("Username is required.");
            if (b.SslMode is not (MySqlSslMode.Required or MySqlSslMode.VerifyCA or MySqlSslMode.VerifyFull))
                throw new ArgumentException("TLS is required (SslMode=Required or stronger).");
            if (b.AllowLoadLocalInfile)
                throw new ArgumentException("AllowLoadLocalInfile is not allowed.");
        }

        public async Task<SourceTestResult> TestAsync(string connectionString, CancellationToken cancellationToken)
        {
            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // GRANTEE in information_schema looks like 'user'@'host'; CURRENT_USER() returns user@host.
            const string sql = @"
SELECT VERSION(),
  (EXISTS (SELECT 1 FROM information_schema.USER_PRIVILEGES
            WHERE GRANTEE = CONCAT('''', SUBSTRING_INDEX(CURRENT_USER(), '@', 1), '''@''', SUBSTRING_INDEX(CURRENT_USER(), '@', -1), '''')
              AND PRIVILEGE_TYPE IN ('INSERT','UPDATE','DELETE'))
   OR EXISTS (SELECT 1 FROM information_schema.SCHEMA_PRIVILEGES
            WHERE GRANTEE = CONCAT('''', SUBSTRING_INDEX(CURRENT_USER(), '@', 1), '''@''', SUBSTRING_INDEX(CURRENT_USER(), '@', -1), '''')
              AND TABLE_SCHEMA = DATABASE()
              AND PRIVILEGE_TYPE IN ('INSERT','UPDATE','DELETE'))
   OR EXISTS (SELECT 1 FROM information_schema.TABLE_PRIVILEGES
            WHERE GRANTEE = CONCAT('''', SUBSTRING_INDEX(CURRENT_USER(), '@', 1), '''@''', SUBSTRING_INDEX(CURRENT_USER(), '@', -1), '''')
              AND TABLE_SCHEMA = DATABASE()
              AND PRIVILEGE_TYPE IN ('INSERT','UPDATE','DELETE'))) AS can_write;";

            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 15 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var version = "MySQL " + ConnectorText.Str(reader.GetValue(0));
            bool? canWrite = reader.IsDBNull(1) ? null : Convert.ToInt64(reader.GetValue(1)) == 1;
            return new SourceTestResult(ConnectorText.ShortVersion(version), canWrite);
        }

        public async Task<List<SourceColumn>> GetColumnsAsync(
            string connectionString, string? schemaFilter, string? tableFilter, CancellationToken cancellationToken)
        {
            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // Only the database named in the connection is scanned.
            const string sql = @"
SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE()
  AND (@schemaFilter IS NULL OR TABLE_SCHEMA = @schemaFilter)
  AND (@tableFilter IS NULL OR TABLE_NAME LIKE CONCAT('%', @tableFilter, '%'))
ORDER BY TABLE_NAME, ORDINAL_POSITION;";

            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.AddWithValue("@schemaFilter", (object?)ConnectorText.NullIfBlank(schemaFilter) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@tableFilter", (object?)ConnectorText.NullIfBlank(tableFilter) ?? DBNull.Value);

            var results = new List<SourceColumn>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(new SourceColumn(
                    ConnectorText.Str(reader.GetValue(0)),
                    ConnectorText.Str(reader.GetValue(1)),
                    ConnectorText.Str(reader.GetValue(2)),
                    ConnectorText.Str(reader.GetValue(3)),
                    string.Equals(ConnectorText.Str(reader.GetValue(4)), "YES", StringComparison.OrdinalIgnoreCase)));
            }
            return results;
        }

        public async Task<List<SourceTable>> GetTablesAsync(string connectionString, CancellationToken cancellationToken)
        {
            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // TABLE_ROWS is an estimate for InnoDB, which is what we want (no table scan).
            const string sql = @"
SELECT TABLE_SCHEMA, TABLE_NAME,
       CASE TABLE_TYPE WHEN 'VIEW' THEN 'View' ELSE 'Table' END,
       TABLE_ROWS
FROM information_schema.TABLES
WHERE TABLE_SCHEMA = DATABASE()
ORDER BY TABLE_NAME;";

            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 60 };
            var results = new List<SourceTable>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(new SourceTable(
                    ConnectorText.Str(reader.GetValue(0)),
                    ConnectorText.Str(reader.GetValue(1)),
                    ConnectorText.Str(reader.GetValue(2)),
                    ConnectorText.ToRowCount(reader.GetValue(3))));
            }
            return results;
        }

        public async Task<List<SourceForeignKey>> GetForeignKeysAsync(string connectionString, CancellationToken cancellationToken)
        {
            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME,
       REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME
FROM information_schema.KEY_COLUMN_USAGE
WHERE TABLE_SCHEMA = DATABASE()
  AND REFERENCED_TABLE_NAME IS NOT NULL;";

            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 60 };
            var results = new List<SourceForeignKey>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(new SourceForeignKey(
                    ConnectorText.Str(reader.GetValue(0)), ConnectorText.Str(reader.GetValue(1)), ConnectorText.Str(reader.GetValue(2)),
                    ConnectorText.Str(reader.GetValue(3)), ConnectorText.Str(reader.GetValue(4)), ConnectorText.Str(reader.GetValue(5))));
            }
            return results;
        }

        public async Task<Dictionary<string, List<string?>>> SampleValuesAsync(
            string connectionString,
            string schemaName,
            string tableName,
            IReadOnlyList<string> columnNames,
            int maxRows,
            CancellationToken cancellationToken)
        {
            if (columnNames.Count == 0)
                return new Dictionary<string, List<string?>>(StringComparer.OrdinalIgnoreCase);

            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // Identifiers come from this source's metadata and are quoted; the row limit is a parameter.
            var sql = $"SELECT {string.Join(", ", columnNames.Select(Quote))} FROM {Quote(schemaName)}.{Quote(tableName)} LIMIT @maxRows;";
            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 15 };
            cmd.Parameters.AddWithValue("@maxRows", Math.Clamp(maxRows, 1, 1000));

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadSampleAsync(reader, columnNames, cancellationToken);
        }

        public async Task<List<string>> FindLookupKeysAsync(
            string connectionString, string schemaName, string tableName, string keyColumn, string matchColumn,
            IReadOnlyList<object> values, bool ignoreCase, int maxKeys, CancellationToken cancellationToken)
        {
            if (values.Count == 0) return new List<string>();

            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // The usual *_ci collations already ignore case, and keep the index usable.
            var names = values.Select((_, i) => "@v" + i).ToList();
            var sql = $"SELECT DISTINCT {Quote(keyColumn)} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {Quote(matchColumn)} IN ({string.Join(", ", names)}) AND {Quote(keyColumn)} IS NOT NULL LIMIT @max";
            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 30 };
            cmd.Parameters.AddWithValue("@max", Math.Clamp(maxKeys, 1, 50));
            for (var i = 0; i < values.Count; i++)
                cmd.Parameters.AddWithValue(names[i], values[i]);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadKeysAsync(reader, cancellationToken);
        }

        public async Task<List<Dictionary<string, string?>>> ReadRowsByKeyAsync(
            string connectionString, string schemaName, string tableName, string keyColumn,
            IReadOnlyList<string> columns, IReadOnlyList<string> keyValues, int maxRows, CancellationToken cancellationToken)
        {
            if (keyValues.Count == 0 || columns.Count == 0) return new List<Dictionary<string, string?>>();

            await using var conn = new MySqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            var names = keyValues.Select((_, i) => "@k" + i).ToList();
            var select = string.Join(", ", columns.Select(Quote));
            var sql = $"SELECT {select} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {Quote(keyColumn)} IN ({string.Join(", ", names)}) LIMIT @max";
            await using var cmd = new MySqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.AddWithValue("@max", Math.Clamp(maxRows, 1, 100000));
            for (var i = 0; i < keyValues.Count; i++)
                cmd.Parameters.AddWithValue(names[i], keyValues[i]);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadRowsAsync(reader, cancellationToken);
        }

        private static string Quote(string name) => "`" + name.Replace("`", "``") + "`";

        public string DescribeFailure(Exception exception) => exception switch
        {
            MySqlException { ErrorCode: MySqlErrorCode.AccessDenied } => "Login failed. Check the username and password.",
            MySqlException { ErrorCode: MySqlErrorCode.UnknownDatabase } => "The database name was not found.",
            MySqlException { ErrorCode: MySqlErrorCode.DatabaseAccessDenied } => "This login cannot open the database.",
            MySqlException { ErrorCode: MySqlErrorCode.UnableToConnectToHost } =>
                "Kavach could not reach the server. Check host, port and that Kavach's IP is allowed in the firewall.",
            MySqlException e when e.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                               || e.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) =>
                "TLS failed. Enable TLS on the server, or tick 'Trust server certificate' for a self-signed certificate.",
            OperationCanceledException or TimeoutException => "The server did not answer in time. Check host, port and firewall.",
            _ => "Unable to connect. Verify host, port, TLS and credentials."
        };
    }
}
