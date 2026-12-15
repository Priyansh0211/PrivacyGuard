using System.Data.Common;
using System.Globalization;
using Npgsql;
using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    /// <summary>
    /// Erasure on PostgreSQL sources (Step 7). PostgreSQL has no LIMIT on UPDATE/DELETE, so each chunk
    /// picks its rows by ctid in a sub-query.
    /// </summary>
    public sealed class PostgreSqlErasureExecutor : RelationalErasureExecutorBase
    {
        private static readonly HashSet<string> StringTypes = new(StringComparer.OrdinalIgnoreCase)
            { "character varying", "varchar", "character", "char", "bpchar", "text", "citext" };
        private static readonly HashSet<string> DateTypes = new(StringComparer.OrdinalIgnoreCase)
            { "date", "timestamp without time zone", "timestamp with time zone", "time without time zone" };
        private static readonly HashSet<string> NumberTypes = new(StringComparer.OrdinalIgnoreCase)
            { "smallint", "integer", "bigint", "numeric", "decimal", "real", "double precision" };

        public override DataSourceDbType DbType => DataSourceDbType.PostgreSql;

        protected override DbConnection CreateConnection(string connectionString)
        {
            var b = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 15 };
            return new NpgsqlConnection(b.ConnectionString);
        }

        protected override string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

        protected override async Task<Dictionary<string, ColMeta>> LoadColumnsAsync(
            DbConnection conn, string schema, string table, int timeout, CancellationToken ct)
        {
            const string sql = @"
SELECT c.column_name,
       LOWER(CASE WHEN c.data_type = 'USER-DEFINED' THEN c.udt_name ELSE c.data_type END),
       c.character_maximum_length,
       c.is_nullable,
       (c.is_generated = 'ALWAYS'),
       (c.is_identity = 'YES' AND c.identity_generation = 'ALWAYS'),
       EXISTS (
           SELECT 1
           FROM pg_index i
           JOIN pg_class t ON t.oid = i.indrelid
           JOIN pg_namespace n ON n.oid = t.relnamespace
           JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = i.indkey[0]
           WHERE i.indisunique AND i.indnkeyatts = 1
             AND n.nspname = c.table_schema AND t.relname = c.table_name AND a.attname = c.column_name)
FROM information_schema.columns c
WHERE c.table_schema = @schema AND c.table_name = @table";

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeout;
            cmd.Parameters.Add(new NpgsqlParameter("@schema", schema));
            cmd.Parameters.Add(new NpgsqlParameter("@table", table));

            var cols = new Dictionary<string, ColMeta>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var name = reader.GetString(0);
                cols[name] = new ColMeta(
                    name,
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture),
                    string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase),
                    !reader.IsDBNull(4) && reader.GetBoolean(4),
                    !reader.IsDBNull(5) && reader.GetBoolean(5),
                    reader.GetBoolean(6));
            }
            return cols;
        }

        protected override async Task<List<(string Child, string Parent)>> LoadForeignKeysAsync(
            DbConnection conn, int timeout, CancellationToken ct)
        {
            const string sql = @"
SELECT DISTINCT cn.nspname, c.relname, pn.nspname, p.relname
FROM pg_constraint k
JOIN pg_class c ON c.oid = k.conrelid
JOIN pg_namespace cn ON cn.oid = c.relnamespace
JOIN pg_class p ON p.oid = k.confrelid
JOIN pg_namespace pn ON pn.oid = p.relnamespace
WHERE k.contype = 'f'";

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeout;

            var edges = new List<(string, string)>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                edges.Add((TableKey(reader.GetString(0), reader.GetString(1)),
                           TableKey(reader.GetString(2), reader.GetString(3))));
            }
            return edges;
        }

        // random() and clock_timestamp() change on every row, so every row gets its own token.
        protected override string RandomTokenSql(int length) =>
            $"LEFT('{TokenPrefix}' || md5(random()::text || clock_timestamp()::text), {length})";

        protected override string ChunkedDeleteSql(string tableQuoted, string where) =>
            $"DELETE FROM {tableQuoted} WHERE ctid IN (SELECT ctid FROM {tableQuoted} WHERE {where} LIMIT @chunk)";

        protected override string ChunkedUpdateSql(string tableQuoted, string setSql, string where) =>
            $"UPDATE {tableQuoted} SET {setSql} WHERE ctid IN (SELECT ctid FROM {tableQuoted} WHERE {where} LIMIT @chunk)";

        protected override object? DateMaskValue(string type) => type switch
        {
            "date" => new DateOnly(1900, 1, 1),
            "timestamp without time zone" => new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
            "timestamp with time zone" => new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "time without time zone" => TimeSpan.Zero,
            _ => null
        };

        protected override bool IsStringType(string type) => StringTypes.Contains(type);
        protected override bool IsDateType(string type) => DateTypes.Contains(type);
        protected override bool IsNumberType(string type) => NumberTypes.Contains(type);

        protected override object? ConvertKey(string value, ColMeta keyColumn, out bool typeSupported)
        {
            var type = keyColumn.TypeName.ToLowerInvariant();
            if (type == "uuid")
            {
                typeSupported = true;
                return Guid.TryParse(value.Trim(), out var g) ? g : null;
            }
            return ConvertCommonKey(value, type, IsStringType(type), out typeSupported);
        }

        public override ErasureFailureInfo? Classify(Exception exception)
        {
            if (exception is PostgresException pg)
            {
                var state = pg.SqlState;
                if (state is "42501" or "28000" or "28P01")
                    return new(true, "Permission denied on a mapped object, or the execution login was rejected. Grant the minimum rights using the onboarding script.");
                if (state is "42P01" or "42703")
                    return new(true, "A mapped table or column no longer exists or is not visible. Re-run discovery and review the mapping.");
                if (state == "23503")
                    return new(true, "A foreign key blocks this change. Map the table as Mask instead of Delete, or delete the child tables too.");
                if (state == "23502")
                    return new(true, "A NOT NULL column cannot be set to NULL. Use a constant mask strategy for it.");
                if (state == "23505")
                    return new(true, "A UNIQUE constraint blocks the mask value. Use the unique-token strategy for this column.");
                if (state == "22001")
                    return new(true, "The mask value is longer than the column allows.");
                if (state is "22P02" or "22003" or "22007" or "22008" or "42804" or "42883")
                    return new(true, "The identity key or mask value does not match the column data type.");
                if (state == "25006")
                    return new(true, "The server is read-only. Point the execution login at the primary server.");
                if (state is "40001" or "40P01" or "55P03" or "57014")
                    return new(false, "Temporary database error (lock timeout, deadlock or statement timeout). The job will retry.");
            }

            if (exception is NpgsqlException npg)
            {
                return npg.IsTransient
                    ? new(false, "Temporary database error (timeout, deadlock or network). The job will retry.")
                    : new(false, "Execution failed against the target PostgreSQL server. Check connectivity and permissions.");
            }

            return null;
        }
    }
}
