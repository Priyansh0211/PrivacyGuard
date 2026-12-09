using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    // Config ki galti (permission, FK, UNIQUE, missing column...). Retry se theek nahi hoga.
    public sealed class PermanentErasureException : Exception
    {
        public PermanentErasureException(string message) : base(message) { }
    }

    // Job cancel hua ya lease kho gaya: worker ko chup-chaap ruk jana hai
    public sealed class LeaseLostException : Exception
    {
        public LeaseLostException() : base("The job lease was lost or the job was cancelled.") { }
    }

    public sealed record ErasureExecutionResult(int MatchedRows, int AffectedRows, bool Verified);

    public static class SqlServerErasureExecutor
    {
        private const string TokenPrefix = "RDX";
        private const string ConstantMask = "REDACTED";

        private sealed record ColMeta(
            string Name, string TypeName, int MaxChars, bool IsNullable,
            bool IsComputed, bool IsIdentity, bool IsSingleColumnUnique);

        private sealed class MaskPlan
        {
            public string SetSql { get; init; } = "";
            public string NeedsMaskingPredicate { get; init; } = "";
            public List<Func<SqlParameter>> Parameters { get; } = new();
        }

        private sealed class GroupPlan
        {
            public string Key { get; init; } = "";
            public string TableQuoted { get; init; } = "";
            public string KeyColumnQuoted { get; init; } = "";
            public ColMeta KeyMeta { get; init; } = null!;
            public bool IsDelete { get; init; }
            public List<MaskPlan> Masks { get; } = new();
        }

        // ------------------------------------------------------------------ public API
        public static async Task<ErasureExecutionResult> ExecuteAsync(
            string connectionString,
            IReadOnlyList<SchemaFieldMapping> mappings,
            IReadOnlyList<string> lookupValues,
            int chunkSize,
            int commandTimeoutSeconds,
            Func<CancellationToken, Task<bool>> heartbeat,
            CancellationToken ct)
        {
            chunkSize = Math.Clamp(chunkSize, 100, 50000);
            commandTimeoutSeconds = Math.Clamp(commandTimeoutSeconds, 10, 900);

            var builder = new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = 15 };
            await using var conn = new SqlConnection(builder.ConnectionString);
            await conn.OpenAsync(ct);

            // 1) Live schema metadata: har mapped table ke columns, types, nullable, UNIQUE
            var tableMeta = new Dictionary<string, Dictionary<string, ColMeta>>();
            foreach (var t in mappings.Select(m => (m.SchemaName, m.TableName)).Distinct())
            {
                var key = TableKey(t.SchemaName, t.TableName);
                if (tableMeta.ContainsKey(key)) continue;

                var cols = await LoadColumnsAsync(conn, t.SchemaName, t.TableName, commandTimeoutSeconds, ct);
                if (cols.Count == 0)
                    throw new PermanentErasureException(
                        $"Table '{t.SchemaName}.{t.TableName}' was not found or is not accessible.");
                tableMeta[key] = cols;
            }

            // 2) Per table plan banao (validation yahin hoti hai) aur delete tables ko FK order me lagao
            var plans = BuildPlans(mappings, tableMeta);
            plans = await OrderPlansAsync(conn, plans, commandTimeoutSeconds, ct);

            int matched = 0, affected = 0;
            bool verified = true;

            foreach (var lookup in lookupValues)
            {
                var hints = new Dictionary<GroupPlan, int>();

                foreach (var plan in plans)
                {
                    var c = await CountAsync(conn, plan, lookup, commandTimeoutSeconds, ct);
                    hints[plan] = c;
                    matched += c;
                }

                foreach (var plan in plans)
                {
                    affected += await RunPlanAsync(conn, plan, lookup, hints[plan], chunkSize,
                        commandTimeoutSeconds, heartbeat, ct);
                }

                // Asli verification: ab kuch bacha hai?
                foreach (var plan in plans)
                {
                    if (await CountAsync(conn, plan, lookup, commandTimeoutSeconds, ct) > 0)
                        verified = false;
                }
            }

            return new ErasureExecutionResult(matched, affected, verified);
        }

        // SqlException ko permanent ya transient me baanto. Message me server/login ka naam kabhi nahi.
        public static (bool Permanent, string Message) ClassifySqlException(SqlException ex)
        {
            foreach (SqlError err in ex.Errors)
            {
                switch (err.Number)
                {
                    case 229:
                    case 230:
                    case 262:
                    case 297:
                    case 300:
                        return (true, "Permission denied on a mapped object. Grant the minimum rights using the onboarding script.");
                    case 207:
                    case 208:
                    case 4104:
                        return (true, "A mapped table or column no longer exists or is not visible. Re-run discovery and review the mapping.");
                    case 547:
                        return (true, "A foreign key blocks this change. Map the table as Mask instead of Delete, or delete the child tables too.");
                    case 515:
                        return (true, "A NOT NULL column cannot be set to NULL. Use a constant mask strategy for it.");
                    case 2601:
                    case 2627:
                        return (true, "A UNIQUE constraint blocks the mask value. Use the unique-token strategy for this column.");
                    case 8152:
                    case 2628:
                        return (true, "The mask value is longer than the column allows.");
                    case 241:
                    case 242:
                    case 245:
                    case 295:
                    case 8114:
                    case 8115:
                        return (true, "The identity key or mask value does not match the column data type.");
                }
            }

            return ex.IsTransient
                ? (false, "Temporary database error (timeout, deadlock or network). The job will retry.")
                : (false, "Execution failed against the target SQL Server. Check connectivity and permissions.");
        }

        // ------------------------------------------------------------------ metadata
        private static string TableKey(string schema, string table) =>
            $"{schema}.{table}".ToLowerInvariant();

        private static string Quote(string identifier) =>
            "[" + identifier.Replace("]", "]]") + "]";

        private static PermanentErasureException Perm(string message) => new(message);

        private static async Task<Dictionary<string, ColMeta>> LoadColumnsAsync(
            SqlConnection conn, string schema, string table, int timeout, CancellationToken ct)
        {
            const string sql = @"
SELECT c.name,
       t.name AS type_name,
       CASE WHEN c.max_length = -1 THEN 2147483647
            WHEN t.name IN ('nchar','nvarchar') THEN c.max_length / 2
            ELSE c.max_length END AS max_chars,
       c.is_nullable, c.is_computed, c.is_identity,
       CASE WHEN EXISTS (
            SELECT 1
            FROM sys.index_columns ic
            JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            WHERE ic.object_id = c.object_id AND ic.column_id = c.column_id
              AND i.is_unique = 1 AND ic.is_included_column = 0
              AND (SELECT COUNT(*) FROM sys.index_columns ic2
                   WHERE ic2.object_id = ic.object_id AND ic2.index_id = ic.index_id
                     AND ic2.is_included_column = 0) = 1)
            THEN 1 ELSE 0 END AS is_single_unique
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.system_type_id
WHERE c.object_id = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@table));";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = timeout };
            cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
            cmd.Parameters.Add("@table", SqlDbType.NVarChar, 128).Value = table;

            var cols = new Dictionary<string, ColMeta>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var name = reader.GetString(0);
                cols[name] = new ColMeta(
                    name,
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4),
                    reader.GetBoolean(5),
                    reader.GetInt32(6) == 1);
            }
            return cols;
        }

        // ------------------------------------------------------------------ planning
        private static List<GroupPlan> BuildPlans(
            IReadOnlyList<SchemaFieldMapping> mappings,
            Dictionary<string, Dictionary<string, ColMeta>> tableMeta)
        {
            var plans = new List<GroupPlan>();

            // Ek table + ek lookup key = ek plan (ek hi DELETE ya ek hi UPDATE)
            var groups = mappings.GroupBy(m =>
                $"{TableKey(m.SchemaName, m.TableName)}|{m.LookupKeyColumn.ToLowerInvariant()}");

            foreach (var g in groups)
            {
                var first = g.First();
                var cols = tableMeta[TableKey(first.SchemaName, first.TableName)];

                if (!cols.TryGetValue(first.LookupKeyColumn, out var keyMeta))
                    throw Perm($"Lookup column '{first.LookupKeyColumn}' was not found in {first.SchemaName}.{first.TableName}.");

                var plan = new GroupPlan
                {
                    Key = TableKey(first.SchemaName, first.TableName),
                    TableQuoted = Quote(first.SchemaName) + "." + Quote(first.TableName),
                    KeyColumnQuoted = Quote(keyMeta.Name),
                    KeyMeta = keyMeta,
                    IsDelete = g.Any(m => m.ActionOnErase == ErasureActionType.Delete)
                };

                if (!plan.IsDelete)
                {
                    int index = 0;
                    foreach (var m in g)
                    {
                        if (!cols.TryGetValue(m.ColumnName, out var meta))
                            throw Perm($"Column '{m.ColumnName}' was not found in {m.SchemaName}.{m.TableName}.");

                        if (string.Equals(m.ColumnName, m.LookupKeyColumn, StringComparison.OrdinalIgnoreCase))
                            throw Perm($"The lookup key column '{m.ColumnName}' cannot be masked. Map the table as Delete or choose another column.");

                        plan.Masks.Add(BuildMaskPlan(m, meta, index++));
                    }
                }

                plans.Add(plan);
            }

            return plans;
        }

        private static MaskPlan NullPlan(string q) => new()
        {
            SetSql = $"{q} = NULL",
            NeedsMaskingPredicate = $"{q} IS NOT NULL"
        };

        private static MaskPlan BuildMaskPlan(SchemaFieldMapping m, ColMeta meta, int index)
        {
            var q = Quote(meta.Name);
            var p = "@m" + index;
            var type = meta.TypeName.ToLowerInvariant();

            if (meta.IsComputed || meta.IsIdentity)
                throw Perm($"Column '{meta.Name}' is computed or an identity column and cannot be masked.");

            var isString = type is "char" or "varchar" or "nchar" or "nvarchar";
            var isDate = type is "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" or "time";
            var isNumber = type is "int" or "bigint" or "smallint" or "tinyint" or "bit" or "decimal"
                                  or "numeric" or "money" or "smallmoney" or "float" or "real";

            // UNIQUE column par sirf string token safe hai (SQL Server me UNIQUE index me ek hi NULL / ek hi constant chalta hai)
            if (meta.IsSingleColumnUnique && !isString)
                throw Perm($"Column '{meta.Name}' has a UNIQUE index and type '{type}'. It cannot be masked safely. Map the table as Delete or exempt this column.");

            var wantNull = m.ActionOnErase == ErasureActionType.Nullify || m.MaskStrategy == MaskStrategyType.Null;
            if (wantNull && meta.IsNullable && !meta.IsSingleColumnUnique)
                return NullPlan(q);

            if (isString)
            {
                var len = meta.MaxChars;
                var needsToken = meta.IsSingleColumnUnique || m.MaskStrategy == MaskStrategyType.RowUniqueToken;

                if (needsToken)
                {
                    var tokenLen = Math.Min(len, 32);
                    if (tokenLen < TokenPrefix.Length)
                    {
                        if (meta.IsNullable && !meta.IsSingleColumnUnique) return NullPlan(q);
                        throw Perm($"Column '{meta.Name}' is too short ({len} characters) for a mask token.");
                    }

                    return new MaskPlan
                    {
                        SetSql = $"{q} = LEFT('{TokenPrefix}' + REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), {tokenLen})",
                        NeedsMaskingPredicate =
                            $"({q} IS NOT NULL AND DATALENGTH({q}) > 0 AND NOT (LEFT({q}, {TokenPrefix.Length}) = '{TokenPrefix}' AND LEN({q}) = {tokenLen}))"
                    };
                }

                if (m.MaskStrategy == MaskStrategyType.PartialMask)
                {
                    // Dhyan: partial mask me aakhri 4 characters bache rehte hain (poora erasure nahi)
                    var masked = $"((LEN({q}) <= 4 AND {q} = REPLICATE('X', LEN({q}))) OR (LEN({q}) > 4 AND LEFT({q}, LEN({q}) - 4) = REPLICATE('X', LEN({q}) - 4)))";
                    return new MaskPlan
                    {
                        SetSql = $"{q} = CASE WHEN LEN({q}) > 4 THEN REPLICATE('X', LEN({q}) - 4) + RIGHT({q}, 4) ELSE REPLICATE('X', LEN({q})) END",
                        NeedsMaskingPredicate = $"({q} IS NOT NULL AND DATALENGTH({q}) > 0 AND NOT {masked})"
                    };
                }

                var constant = ConstantMask;
                if (len < constant.Length) constant = constant.Substring(0, Math.Max(len, 1));

                var plan = new MaskPlan
                {
                    SetSql = $"{q} = {p}",
                    NeedsMaskingPredicate = $"({q} IS NOT NULL AND DATALENGTH({q}) > 0 AND {q} <> {p})"
                };
                plan.Parameters.Add(() => new SqlParameter(p, SqlDbType.NVarChar, 64) { Value = constant });
                return plan;
            }

            if (isDate)
            {
                if (meta.IsNullable) return NullPlan(q);

                var plan = new MaskPlan
                {
                    SetSql = $"{q} = {p}",
                    NeedsMaskingPredicate = $"({q} <> {p})"
                };

                if (type == "time")
                    plan.Parameters.Add(() => new SqlParameter(p, SqlDbType.Time) { Value = TimeSpan.Zero });
                else if (type == "datetimeoffset")
                    plan.Parameters.Add(() => new SqlParameter(p, SqlDbType.DateTimeOffset) { Value = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero) });
                else
                    plan.Parameters.Add(() => new SqlParameter(p, SqlDbType.DateTime2) { Value = new DateTime(1900, 1, 1) });

                return plan;
            }

            if (isNumber)
            {
                if (meta.IsNullable) return NullPlan(q);

                var plan = new MaskPlan
                {
                    SetSql = $"{q} = {p}",
                    NeedsMaskingPredicate = $"({q} <> {p})"
                };
                plan.Parameters.Add(() => new SqlParameter(p, SqlDbType.Int) { Value = 0 });
                return plan;
            }

            // uniqueidentifier, binary, xml, text...: sirf nullable ho to NULL
            if (meta.IsNullable && !meta.IsSingleColumnUnique) return NullPlan(q);

            throw Perm($"Data type '{meta.TypeName}' of column '{meta.Name}' cannot be masked safely. Use Nullify (if the column allows NULL), Delete or exempt it.");
        }

        private static SqlParameter BuildKeyParameter(string value, ColMeta meta)
        {
            var type = meta.TypeName.ToLowerInvariant();
            var v = value.Trim();

            SqlParameter P(SqlDbType t, object val) => new("@k", t) { Value = val };

            switch (type)
            {
                case "int":
                    if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return P(SqlDbType.Int, i);
                    break;
                case "bigint":
                    if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return P(SqlDbType.BigInt, l);
                    break;
                case "smallint":
                    if (short.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)) return P(SqlDbType.SmallInt, s);
                    break;
                case "tinyint":
                    if (byte.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)) return P(SqlDbType.TinyInt, b);
                    break;
                case "uniqueidentifier":
                    if (Guid.TryParse(v, out var g)) return P(SqlDbType.UniqueIdentifier, g);
                    break;
                case "decimal":
                case "numeric":
                    if (decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
                    {
                        var scale = (byte)((decimal.GetBits(d)[3] >> 16) & 0xFF);
                        return new SqlParameter("@k", SqlDbType.Decimal) { Value = d, Precision = 38, Scale = scale };
                    }
                    break;
                case "char":
                case "varchar":
                case "nchar":
                case "nvarchar":
                    {
                        // Value ko kabhi kaatna nahi (warna doosre record se match ho sakta hai)
                        var dbType = type.StartsWith("n") ? SqlDbType.NVarChar : SqlDbType.VarChar;
                        var size = meta.MaxChars == int.MaxValue ? -1 : Math.Max(meta.MaxChars, value.Length);
                        return new SqlParameter("@k", dbType, size) { Value = value };
                    }
                default:
                    throw Perm($"Lookup column type '{meta.TypeName}' is not supported.");
            }

            throw Perm($"The stored identity key is not valid for the lookup column type '{meta.TypeName}'.");
        }

        // Delete tables ko child-pehle order me lagao (best effort). Mask plans pehle.
        private static async Task<List<GroupPlan>> OrderPlansAsync(
            SqlConnection conn, List<GroupPlan> plans, int timeout, CancellationToken ct)
        {
            var masks = plans.Where(p => !p.IsDelete).ToList();
            var deletes = plans.Where(p => p.IsDelete).ToList();
            if (deletes.Count < 2) return masks.Concat(deletes).ToList();

            var edges = new List<(string Child, string Parent)>();
            try
            {
                const string sql = @"
SELECT OBJECT_SCHEMA_NAME(fk.parent_object_id), OBJECT_NAME(fk.parent_object_id),
       OBJECT_SCHEMA_NAME(fk.referenced_object_id), OBJECT_NAME(fk.referenced_object_id)
FROM sys.foreign_keys fk;";

                await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = timeout };
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2) || reader.IsDBNull(3)) continue;
                    edges.Add((TableKey(reader.GetString(0), reader.GetString(1)),
                               TableKey(reader.GetString(2), reader.GetString(3))));
                }
            }
            catch (SqlException)
            {
                // FK metadata dikhai na de to bhi chalo: order sirf optimization hai
            }

            var remaining = new List<GroupPlan>(deletes);
            var ordered = new List<GroupPlan>();
            while (remaining.Count > 0)
            {
                // Aisa plan jiski table ko koi bacha hua delete-plan reference nahi karta
                var next = remaining.FirstOrDefault(p =>
                    !remaining.Any(c => !ReferenceEquals(c, p) && edges.Contains((c.Key, p.Key))));

                if (next == null)
                {
                    ordered.AddRange(remaining); // cycle: jaisa hai waisa
                    break;
                }

                ordered.Add(next);
                remaining.Remove(next);
            }

            return masks.Concat(ordered).ToList();
        }

        // ------------------------------------------------------------------ execution
        private static void AddParameters(SqlCommand cmd, GroupPlan plan, string lookup)
        {
            cmd.Parameters.Add(BuildKeyParameter(lookup, plan.KeyMeta));
            foreach (var m in plan.Masks)
                foreach (var factory in m.Parameters)
                    cmd.Parameters.Add(factory());
        }

        private static string BuildWhere(GroupPlan plan)
        {
            var where = $"{plan.KeyColumnQuoted} = @k";
            if (!plan.IsDelete)
                where += " AND (" + string.Join(" OR ", plan.Masks.Select(m => m.NeedsMaskingPredicate)) + ")";
            return where;
        }

        private static async Task<int> CountAsync(
            SqlConnection conn, GroupPlan plan, string lookup, int timeout, CancellationToken ct)
        {
            var sql = $"SELECT COUNT_BIG(1) FROM {plan.TableQuoted} WHERE {BuildWhere(plan)};";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = timeout };
            AddParameters(cmd, plan, lookup);

            var result = await cmd.ExecuteScalarAsync(ct);
            var count = Convert.ToInt64(result ?? 0L, CultureInfo.InvariantCulture);
            return (int)Math.Min(count, int.MaxValue);
        }

        private static async Task<int> RunPlanAsync(
            SqlConnection conn, GroupPlan plan, string lookup, int matchedHint, int chunkSize,
            int timeout, Func<CancellationToken, Task<bool>> heartbeat, CancellationToken ct)
        {
            if (matchedHint == 0) return 0;

            string sql = plan.IsDelete
                ? $"DELETE TOP (@chunk) FROM {plan.TableQuoted} WHERE {BuildWhere(plan)};"
                : $"UPDATE TOP (@chunk) {plan.TableQuoted} SET {string.Join(", ", plan.Masks.Select(m => m.SetSql))} WHERE {BuildWhere(plan)};";

            int total = 0;
            // Guard: kisi bhi halat me infinite loop nahi
            int maxIterations = (matchedHint / chunkSize) + 3;

            for (int i = 0; i < maxIterations; i++)
            {
                ct.ThrowIfCancellationRequested();

                int rows;
                await using (var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
                {
                    await using var cmd = new SqlCommand(sql, conn, tx) { CommandTimeout = timeout };
                    cmd.Parameters.Add(new SqlParameter("@chunk", SqlDbType.Int) { Value = chunkSize });
                    AddParameters(cmd, plan, lookup);

                    rows = await cmd.ExecuteNonQueryAsync(ct);
                    await tx.CommitAsync(ct);
                }

                total += rows;
                if (rows < chunkSize) break;

                if (!await heartbeat(ct)) throw new LeaseLostException();
            }

            return total;
        }
    }
}