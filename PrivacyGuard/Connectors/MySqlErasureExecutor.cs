using System.Data.Common;
using System.Globalization;
using MySqlConnector;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    /// <summary>
    /// Erasure on MySQL / MariaDB sources (Step 7). The "schema" of a mapping is the database name,
    /// as the MySQL connector reports it.
    /// </summary>
    public sealed class MySqlErasureExecutor : RelationalErasureExecutorBase
    {
        private static readonly HashSet<string> StringTypes = new(StringComparer.OrdinalIgnoreCase)
            { "char", "varchar", "tinytext", "text", "mediumtext", "longtext" };
        private static readonly HashSet<string> DateTypes = new(StringComparer.OrdinalIgnoreCase)
            { "date", "datetime", "timestamp", "time" };
        private static readonly HashSet<string> NumberTypes = new(StringComparer.OrdinalIgnoreCase)
            { "tinyint", "smallint", "mediumint", "int", "integer", "bigint", "decimal", "numeric", "float", "double", "real" };

        public override DataSourceDbType DbType => DataSourceDbType.MySql;

        protected override DbConnection CreateConnection(string connectionString)
        {
            var b = new MySqlConnectionStringBuilder(connectionString) { ConnectionTimeout = 15 };
            return new MySqlConnection(b.ConnectionString);
        }

        protected override string Quote(string identifier) => "`" + identifier.Replace("`", "``") + "`";

        protected override async Task<Dictionary<string, ColMeta>> LoadColumnsAsync(
            DbConnection conn, string schema, string table, int timeout, CancellationToken ct)
        {
            const string sql = @"
SELECT c.COLUMN_NAME, LOWER(c.DATA_TYPE), c.CHARACTER_MAXIMUM_LENGTH, c.IS_NULLABLE, COALESCE(c.EXTRA, ''),
       CASE WHEN EXISTS (
            SELECT 1 FROM information_schema.STATISTICS s
            WHERE s.TABLE_SCHEMA = c.TABLE_SCHEMA AND s.TABLE_NAME = c.TABLE_NAME
              AND s.COLUMN_NAME = c.COLUMN_NAME AND s.NON_UNIQUE = 0
              AND (SELECT COUNT(*) FROM information_schema.STATISTICS s2
                   WHERE s2.TABLE_SCHEMA = s.TABLE_SCHEMA AND s2.TABLE_NAME = s.TABLE_NAME
                     AND s2.INDEX_NAME = s.INDEX_NAME) = 1)
            THEN 1 ELSE 0 END
FROM information_schema.COLUMNS c
WHERE c.TABLE_SCHEMA = @schema AND c.TABLE_NAME = @table";

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeout;
            cmd.Parameters.Add(new MySqlParameter("@schema", schema));
            cmd.Parameters.Add(new MySqlParameter("@table", table));

            var cols = new Dictionary<string, ColMeta>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var name = reader.GetString(0);
                var extra = reader.GetString(4);
                cols[name] = new ColMeta(
                    name,
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture),
                    string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase),
                    extra.Contains("GENERATED", StringComparison.OrdinalIgnoreCase),
                    extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase),
                    Convert.ToInt32(reader.GetValue(5), CultureInfo.InvariantCulture) == 1);
            }
            return cols;
        }

        protected override async Task<List<(string Child, string Parent)>> LoadForeignKeysAsync(
            DbConnection conn, int timeout, CancellationToken ct)
        {
            const string sql = @"
SELECT DISTINCT TABLE_SCHEMA, TABLE_NAME, REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME
FROM information_schema.KEY_COLUMN_USAGE
WHERE TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME IS NOT NULL";

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeout;

            var edges = new List<(string, string)>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2) || reader.IsDBNull(3)) continue;
                edges.Add((TableKey(reader.GetString(0), reader.GetString(1)),
                           TableKey(reader.GetString(2), reader.GetString(3))));
            }
            return edges;
        }

        // UUID() is evaluated again for every row of the UPDATE.
        protected override string RandomTokenSql(int length) =>
            $"LEFT(CONCAT('{TokenPrefix}', REPLACE(UUID(), '-', '')), {length})";

        protected override string ChunkedDeleteSql(string tableQuoted, string where) =>
            $"DELETE FROM {tableQuoted} WHERE {where} LIMIT @chunk";

        protected override string ChunkedUpdateSql(string tableQuoted, string setSql, string where) =>
            $"UPDATE {tableQuoted} SET {setSql} WHERE {where} LIMIT @chunk";

        protected override object? DateMaskValue(string type) => type switch
        {
            "time" => TimeSpan.Zero,
            // TIMESTAMP starts in 1970 in MySQL; 1900 would be rejected.
            "timestamp" => new DateTime(1970, 1, 2, 0, 0, 0, DateTimeKind.Unspecified),
            "date" or "datetime" => new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
            _ => null
        };

        protected override bool IsStringType(string type) => StringTypes.Contains(type);
        protected override bool IsDateType(string type) => DateTypes.Contains(type);
        protected override bool IsNumberType(string type) => NumberTypes.Contains(type);

        protected override object? ConvertKey(string value, ColMeta keyColumn, out bool typeSupported) =>
            ConvertCommonKey(value, keyColumn.TypeName.ToLowerInvariant(), IsStringType(keyColumn.TypeName), out typeSupported);

        public override ErasureFailureInfo? Classify(Exception exception)
        {
            if (exception is not MySqlException ex) return null;

            return ex.Number switch
            {
                1044 or 1045 or 1142 or 1143 or 1227 =>
                    new(true, "Permission denied on a mapped object, or the execution login was rejected. Grant the minimum rights using the onboarding script."),
                1146 or 1054 =>
                    new(true, "A mapped table or column no longer exists or is not visible. Re-run discovery and review the mapping."),
                1451 or 1452 =>
                    new(true, "A foreign key blocks this change. Map the table as Mask instead of Delete, or delete the child tables too."),
                1048 or 1364 =>
                    new(true, "A NOT NULL column cannot be set to NULL. Use a constant mask strategy for it."),
                1062 =>
                    new(true, "A UNIQUE constraint blocks the mask value. Use the unique-token strategy for this column."),
                1406 =>
                    new(true, "The mask value is longer than the column allows."),
                1264 or 1292 or 1366 =>
                    new(true, "The identity key or mask value does not match the column data type."),
                1290 or 1836 =>
                    new(true, "The server is read-only. Point the execution login at the primary server."),
                1205 or 1213 =>
                    new(false, "Temporary database error (lock timeout or deadlock). The job will retry."),
                _ => ex.IsTransient
                    ? new(false, "Temporary database error (timeout, deadlock or network). The job will retry.")
                    : new(false, "Execution failed against the target MySQL server. Check connectivity and permissions.")
            };
        }
    }
}
