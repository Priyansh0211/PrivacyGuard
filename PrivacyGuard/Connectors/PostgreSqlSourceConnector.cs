using Npgsql;
using NpgsqlTypes;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    public sealed class PostgreSqlSourceConnector : ISourceConnector
    {
        public DataSourceDbType DbType => DataSourceDbType.PostgreSql;

        public int DefaultPort => 5432;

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
