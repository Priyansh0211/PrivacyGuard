using System.Data;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    public sealed class SqlServerSourceConnector : ISourceConnector
    {
        public DataSourceDbType DbType => DataSourceDbType.SqlServer;

        public int DefaultPort => 1433;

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
