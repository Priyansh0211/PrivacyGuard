using Npgsql;
using NpgsqlTypes;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;

namespace PrivacyGuard.Connectors
{
    public sealed class PostgreSqlSourceConnector : ISourceConnector
    {
        public DataSourceDbType DbType => DataSourceDbType.PostgreSql;

        public int DefaultPort => 5432;
        public string ServerDefaultDatabase => "postgres";

        public async Task<List<string>> ListDatabasesAsync(string connectionString, CancellationToken cancellationToken)
        {
            const string sql = @"SELECT datname FROM pg_database
WHERE datallowconn AND NOT datistemplate AND has_database_privilege(datname, 'CONNECT')
ORDER BY datname;";
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 30 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            var names = new List<string>();
            while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
            return names;
        }


        public string BuildConnectionString(ConnectionDetails d)
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = d.Host,
                Port = d.Port,
                Database = d.DatabaseName,
                Username = d.Username,
                Password = d.Password,
                // Require = encrypted, certificate not checked; VerifyFull = encrypted + CA + host name checked.
                SslMode = d.TrustServerCertificate ? SslMode.Require : SslMode.VerifyFull,
                PersistSecurityInfo = false,
                Timeout = 15,
                CommandTimeout = 60,
                ApplicationName = "Kavach",
                IncludeErrorDetail = false
            };
            return builder.ConnectionString;
        }

        public ConnectionDetails Parse(string connectionString)
        {
            var b = new NpgsqlConnectionStringBuilder(connectionString);
            var host = (b.Host ?? string.Empty).Split(',')[0].Trim();
            return new ConnectionDetails(
                host,
                b.Port == 0 ? DefaultPort : b.Port,
                b.Database ?? string.Empty,
                b.Username ?? string.Empty,
                b.Password ?? string.Empty,
                b.SslMode == SslMode.Require);
        }

        public void Validate(string connectionString)
        {
            NpgsqlConnectionStringBuilder b;
            try
            {
                b = new NpgsqlConnectionStringBuilder(connectionString);
            }
            catch (Exception)
            {
                throw new ArgumentException("Connection string is not a valid PostgreSQL connection string.");
            }

            if (string.IsNullOrWhiteSpace(b.Host) || string.IsNullOrWhiteSpace(b.Database))
                throw new ArgumentException("Server and database name are required.");
            if (string.IsNullOrWhiteSpace(b.Username))
                throw new ArgumentException("Username is required.");
            if (b.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
                throw new ArgumentException("TLS is required (SslMode=Require or stronger).");
            if (b.Host.Contains('/'))
                throw new ArgumentException("Unix socket paths are not allowed.");
        }

        public async Task<SourceTestResult> TestAsync(string connectionString, CancellationToken cancellationToken)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT version(),
       COALESCE((SELECT rolsuper FROM pg_roles WHERE rolname = current_user), false)
    OR EXISTS (SELECT 1 FROM information_schema.table_privileges
               WHERE grantee = current_user
                 AND table_schema NOT IN ('pg_catalog', 'information_schema')
                 AND privilege_type IN ('INSERT', 'UPDATE', 'DELETE'));";

            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 15 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var version = ConnectorText.Str(reader.GetValue(0));
            // "PostgreSQL 16.2 on x86_64-pc-linux-gnu, compiled by ..." -> keep the first part
            var comma = version.IndexOf(" on ", StringComparison.Ordinal);
            if (comma > 0) version = version[..comma];

            bool? canWrite = reader.IsDBNull(1) ? null : reader.GetBoolean(1);
            return new SourceTestResult(ConnectorText.ShortVersion(version), canWrite);
        }

        public async Task<List<SourceColumn>> GetColumnsAsync(
            string connectionString, string? schemaFilter, string? tableFilter, CancellationToken cancellationToken)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT table_schema, table_name, column_name, data_type, is_nullable
FROM information_schema.columns
WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
  AND table_schema NOT LIKE 'pg_toast%'
  AND (@schemaFilter IS NULL OR table_schema = @schemaFilter)
  AND (@tableFilter IS NULL OR table_name ILIKE '%' || @tableFilter || '%')
ORDER BY table_schema, table_name, ordinal_position;";

            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.Add(new NpgsqlParameter("schemaFilter", NpgsqlDbType.Text)
            {
                Value = (object?)ConnectorText.NullIfBlank(schemaFilter) ?? DBNull.Value
            });
            cmd.Parameters.Add(new NpgsqlParameter("tableFilter", NpgsqlDbType.Text)
            {
                Value = (object?)ConnectorText.NullIfBlank(tableFilter) ?? DBNull.Value
            });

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
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // reltuples is the planner's estimate (no table scan); -1 means never analysed.
            const string sql = @"
SELECT n.nspname,
       c.relname,
       CASE WHEN c.relkind IN ('v', 'm') THEN 'View' ELSE 'Table' END,
       c.reltuples
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind IN ('r', 'p', 'v', 'm')
  AND NOT c.relispartition
  AND n.nspname NOT IN ('pg_catalog', 'information_schema')
  AND n.nspname NOT LIKE 'pg_toast%'
  AND n.nspname NOT LIKE 'pg_temp%'
ORDER BY n.nspname, c.relname;";

            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 60 };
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
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // pg_catalog instead of information_schema: the latter hides constraints on tables the login does not own.
            const string sql = @"
SELECT ns.nspname, cl.relname, a.attname, rns.nspname, rcl.relname, ra.attname
FROM pg_constraint con
JOIN pg_class cl      ON cl.oid = con.conrelid
JOIN pg_namespace ns  ON ns.oid = cl.relnamespace
JOIN pg_class rcl     ON rcl.oid = con.confrelid
JOIN pg_namespace rns ON rns.oid = rcl.relnamespace
CROSS JOIN LATERAL unnest(con.conkey, con.confkey) AS k(col, rcol)
JOIN pg_attribute a   ON a.attrelid = con.conrelid AND a.attnum = k.col
JOIN pg_attribute ra  ON ra.attrelid = con.confrelid AND ra.attnum = k.rcol
WHERE con.contype = 'f'
  AND ns.nspname NOT IN ('pg_catalog', 'information_schema');";

            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 60 };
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

            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // Identifiers come from this source's metadata and are quoted; the row limit is a parameter.
            var sql = $"SELECT {string.Join(", ", columnNames.Select(Quote))} FROM {Quote(schemaName)}.{Quote(tableName)} LIMIT @maxRows;";
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 15 };
            cmd.Parameters.AddWithValue("@maxRows", Math.Clamp(maxRows, 1, 1000));

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadSampleAsync(reader, columnNames, cancellationToken);
        }

        public async Task<List<string>> FindLookupKeysAsync(
            string connectionString, string schemaName, string tableName, string keyColumn, string matchColumn,
            IReadOnlyList<object> values, bool ignoreCase, int maxKeys, CancellationToken cancellationToken)
        {
            if (values.Count == 0) return new List<string>();

            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // PostgreSQL compares text with case, so e-mail is matched on lower(column).
            var column = Quote(matchColumn);
            var target = ignoreCase ? $"lower({column}::text)" : column;
            var names = values.Select((_, i) => "@v" + i).ToList();
            var sql = $"SELECT DISTINCT {Quote(keyColumn)} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {target} IN ({string.Join(", ", names)}) AND {Quote(keyColumn)} IS NOT NULL LIMIT @max";
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 30 };
            cmd.Parameters.AddWithValue("@max", Math.Clamp(maxKeys, 1, 50));
            for (var i = 0; i < values.Count; i++)
                cmd.Parameters.AddWithValue(names[i], ignoreCase && values[i] is string s ? s.ToLowerInvariant() : values[i]);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadKeysAsync(reader, cancellationToken);
        }

        public async Task<List<Dictionary<string, string?>>> ReadRowsByKeyAsync(
            string connectionString, string schemaName, string tableName, string keyColumn,
            IReadOnlyList<string> columns, IReadOnlyList<string> keyValues, int maxRows, CancellationToken cancellationToken)
        {
            if (keyValues.Count == 0 || columns.Count == 0) return new List<Dictionary<string, string?>>();

            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // "unknown" typed parameters: PostgreSQL reads them as the key column's own type (int, uuid, text...),
            // so the comparison works and the index on the key column is still used.
            var names = keyValues.Select((_, i) => "@k" + i).ToList();
            var select = string.Join(", ", columns.Select(Quote));
            var sql = $"SELECT {select} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {Quote(keyColumn)} IN ({string.Join(", ", names)}) LIMIT @max";
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.AddWithValue("@max", Math.Clamp(maxRows, 1, 100000));
            for (var i = 0; i < keyValues.Count; i++)
                cmd.Parameters.Add(new NpgsqlParameter(names[i], NpgsqlTypes.NpgsqlDbType.Unknown) { Value = keyValues[i] });

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadRowsAsync(reader, cancellationToken);
        }

        private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

        public string DescribeFailure(Exception exception) => exception switch
        {
            PostgresException { SqlState: "28P01" or "28000" } => "Login failed. Check the username and password.",
            PostgresException { SqlState: "3D000" } => "The database name was not found.",
            PostgresException { SqlState: "42501" } => "This login does not have permission for this action.",
            NpgsqlException e when e.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                                || e.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase)
                                || e.InnerException is System.Security.Authentication.AuthenticationException =>
                "TLS failed. Enable SSL on the server, or tick 'Trust server certificate' for a self-signed certificate.",
            NpgsqlException { InnerException: System.Net.Sockets.SocketException } =>
                "Kavach could not reach the server. Check host, port and that Kavach's IP is allowed in the firewall.",
            OperationCanceledException or TimeoutException => "The server did not answer in time. Check host, port and firewall.",
            _ => "Unable to connect. Verify host, port, TLS and credentials."
        };
    }
}
