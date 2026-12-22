using System.Data;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;

namespace PrivacyGuard.Connectors
{
    public sealed class SqlServerSourceConnector : ISourceConnector
    {
        public DataSourceDbType DbType => DataSourceDbType.SqlServer;

        public int DefaultPort => 1433;
        public string ServerDefaultDatabase => "master";

        public async Task<List<string>> ListDatabasesAsync(string connectionString, CancellationToken cancellationToken)
        {
            // database_id 1-4 = master, tempdb, model, msdb. HAS_DBACCESS = this login can open it.
            const string sql = @"SELECT name FROM sys.databases
WHERE database_id > 4 AND state_desc = 'ONLINE' AND HAS_DBACCESS(name) = 1
ORDER BY name;";
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            var names = new List<string>();
            while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
            return names;
        }


        public string BuildConnectionString(ConnectionDetails d)
        {
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = d.Port == DefaultPort ? d.Host : $"{d.Host},{d.Port}",
                InitialCatalog = d.DatabaseName,
                UserID = d.Username,
                Password = d.Password,
                IntegratedSecurity = false,
                Encrypt = SqlConnectionEncryptOption.Mandatory,
                TrustServerCertificate = d.TrustServerCertificate,
                PersistSecurityInfo = false,
                ConnectTimeout = 15,
                ApplicationName = "Kavach"
            };
            return builder.ConnectionString;
        }

        public ConnectionDetails Parse(string connectionString)
        {
            var b = new SqlConnectionStringBuilder(connectionString);
            var dataSource = b.DataSource ?? string.Empty;
            if (dataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
                dataSource = dataSource[4..];

            var port = DefaultPort;
            var hostPart = dataSource;
            if (dataSource.Contains(','))
            {
                var parts = dataSource.Split(',', 2);
                hostPart = parts[0];
                if (int.TryParse(parts[1].Trim(), out var p)) port = p;
            }

            // Named instance (server\instance) keeps only the host for network checks.
            if (hostPart.Contains('\\'))
                hostPart = hostPart.Split('\\')[0];

            return new ConnectionDetails(
                hostPart.Trim().Trim('[', ']'),
                port,
                b.InitialCatalog ?? string.Empty,
                b.UserID ?? string.Empty,
                b.Password ?? string.Empty,
                b.TrustServerCertificate);
        }

        public void Validate(string connectionString)
        {
            SqlConnectionStringBuilder b;
            try
            {
                b = new SqlConnectionStringBuilder(connectionString);
            }
            catch (Exception)
            {
                throw new ArgumentException("Connection string is not a valid SQL Server connection string.");
            }

            if (string.IsNullOrWhiteSpace(b.DataSource) || string.IsNullOrWhiteSpace(b.InitialCatalog))
                throw new ArgumentException("Server and database name are required.");
            if (b.IntegratedSecurity)
                throw new ArgumentException("Integrated Security is not allowed. Use a SQL login.");
            if (!string.IsNullOrWhiteSpace(b.AttachDBFilename))
                throw new ArgumentException("AttachDbFilename is not allowed.");
            if (!b.Encrypt)
                throw new ArgumentException("TLS is required (Encrypt=True).");
            if (string.IsNullOrWhiteSpace(b.UserID))
                throw new ArgumentException("Username is required.");
        }

        public async Task<SourceTestResult> TestAsync(string connectionString, CancellationToken cancellationToken)
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)) + N' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(128)),
       CASE WHEN IS_SRVROLEMEMBER('sysadmin') = 1
              OR IS_ROLEMEMBER('db_owner') = 1
              OR IS_ROLEMEMBER('db_datawriter') = 1
              OR HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'UPDATE') = 1
              OR HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'DELETE') = 1
            THEN 1 ELSE 0 END;";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var version = "SQL Server " + ConnectorText.Str(reader.GetValue(0));
            bool? canWrite = reader.IsDBNull(1) ? null : Convert.ToInt32(reader.GetValue(1)) == 1;
            return new SourceTestResult(ConnectorText.ShortVersion(version), canWrite);
        }

        public async Task<List<SourceColumn>> GetColumnsAsync(
            string connectionString, string? schemaFilter, string? tableFilter, CancellationToken cancellationToken)
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE
FROM INFORMATION_SCHEMA.COLUMNS
WHERE (@SchemaFilter IS NULL OR TABLE_SCHEMA = @SchemaFilter)
  AND (@TableFilter IS NULL OR TABLE_NAME LIKE '%' + @TableFilter + '%')
ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION;";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.Add("@SchemaFilter", SqlDbType.NVarChar, 128).Value =
                (object?)ConnectorText.NullIfBlank(schemaFilter) ?? DBNull.Value;
            cmd.Parameters.Add("@TableFilter", SqlDbType.NVarChar, 128).Value =
                (object?)ConnectorText.NullIfBlank(tableFilter) ?? DBNull.Value;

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
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // sys.partitions gives the stored row count without scanning the table.
            const string sql = @"
SELECT s.name,
       o.name,
       CASE o.type WHEN 'V' THEN 'View' ELSE 'Table' END,
       (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = o.object_id AND p.index_id IN (0, 1))
FROM sys.objects o
JOIN sys.schemas s ON s.schema_id = o.schema_id
WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
ORDER BY s.name, o.name;";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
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
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            const string sql = @"
SELECT ps.name, pt.name, pc.name, rs.name, rt.name, rc.name
FROM sys.foreign_key_columns fkc
JOIN sys.tables pt  ON pt.object_id = fkc.parent_object_id
JOIN sys.schemas ps ON ps.schema_id = pt.schema_id
JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
JOIN sys.tables rt  ON rt.object_id = fkc.referenced_object_id
JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id;";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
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

            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // Identifiers come from this source's metadata and are quoted; the row limit is a parameter.
            var sql = $"SELECT TOP (@maxRows) {string.Join(", ", columnNames.Select(Quote))} FROM {Quote(schemaName)}.{Quote(tableName)};";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
            cmd.Parameters.AddWithValue("@maxRows", Math.Clamp(maxRows, 1, 1000));

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadSampleAsync(reader, columnNames, cancellationToken);
        }

        public async Task<List<string>> FindLookupKeysAsync(
            string connectionString, string schemaName, string tableName, string keyColumn, string matchColumn,
            IReadOnlyList<object> values, bool ignoreCase, int maxKeys, CancellationToken cancellationToken)
        {
            if (values.Count == 0) return new List<string>();

            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // Case-insensitive collations (the SQL Server default) already ignore case, and keep the index usable.
            var names = values.Select((_, i) => "@v" + i).ToList();
            var sql = $"SELECT DISTINCT TOP (@max) {Quote(keyColumn)} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {Quote(matchColumn)} IN ({string.Join(", ", names)}) AND {Quote(keyColumn)} IS NOT NULL;";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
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

            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            // nvarchar parameter: SQL Server converts it to the key column's type (int, varchar...) itself.
            var names = keyValues.Select((_, i) => "@k" + i).ToList();
            var select = string.Join(", ", columns.Select(Quote));
            var sql = $"SELECT TOP (@max) {select} FROM {Quote(schemaName)}.{Quote(tableName)} " +
                      $"WHERE {Quote(keyColumn)} IN ({string.Join(", ", names)});";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.AddWithValue("@max", Math.Clamp(maxRows, 1, 100000));
            for (var i = 0; i < keyValues.Count; i++)
                cmd.Parameters.AddWithValue(names[i], keyValues[i]);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            return await ConnectorText.ReadRowsAsync(reader, cancellationToken);
        }

        private static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";

        public string DescribeFailure(Exception exception) => exception switch
        {
            SqlException { Number: 18456 } => "Login failed. Check the username and password.",
            SqlException { Number: 4060 } => "The database name was not found, or this login cannot open it.",
            SqlException { Number: -2 } => "The server did not answer in time. Check host, port and firewall.",
            SqlException e when e.Number is 53 or 40 or 10060 or 10061 or 11001 =>
                "Kavach could not reach the server. Check host, port and that Kavach's IP is allowed in the firewall.",
            SqlException e when e.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) =>
                "The TLS certificate was not trusted. Use a certificate from a trusted CA, or tick 'Trust server certificate'.",
            OperationCanceledException or TimeoutException => "The server did not answer in time. Check host, port and firewall.",
            _ => "Unable to connect. Verify host, port, TLS and credentials."
        };
    }
}
