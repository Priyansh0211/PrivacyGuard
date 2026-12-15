using System.Data;
using System.Data.Common;
using System.Globalization;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    /// <summary>
    /// Shared erasure logic for MySQL and PostgreSQL (Step 7). Same rules as the SQL Server executor:
    /// read the live column metadata, plan one DELETE or one UPDATE per table + lookup key, validate every
    /// column before anything changes, run in chunks (one short transaction each, heartbeat in between),
    /// then count again to verify. The engine classes only supply SQL dialect and metadata queries.
    /// </summary>
    public abstract class RelationalErasureExecutorBase : IErasureExecutor
    {
        protected const string TokenPrefix = "RDX";
        protected const string ConstantMask = "REDACTED";
        private const int MaxTokenLength = 32;

        public abstract DataSourceDbType DbType { get; }

        public abstract ErasureFailureInfo? Classify(Exception exception);

        // ------------------------------------------------------------------ engine hooks

        protected sealed record ColMeta(
            string Name,
            string TypeName,
            long? MaxChars,
            bool IsNullable,
            bool IsGenerated,
            bool IsAutoIncrement,
            bool IsSingleColumnUnique);

        protected abstract DbConnection CreateConnection(string connectionString);

        /// <summary>Quotes one identifier (table, schema or column) for this engine.</summary>
        protected abstract string Quote(string identifier);

        /// <summary>Live columns of one table, keyed case-insensitively. Empty when the table is not visible.</summary>
        protected abstract Task<Dictionary<string, ColMeta>> LoadColumnsAsync(
            DbConnection conn, string schema, string table, int timeout, CancellationToken ct);

        /// <summary>(child table key, parent table key) pairs, used to delete child rows before parent rows.</summary>
        protected abstract Task<List<(string Child, string Parent)>> LoadForeignKeysAsync(
            DbConnection conn, int timeout, CancellationToken ct);

        /// <summary>SQL that produces a new random token of the given length on every row.</summary>
        protected abstract string RandomTokenSql(int length);

        /// <summary>DELETE of at most @chunk rows that match <paramref name="where"/>.</summary>
        protected abstract string ChunkedDeleteSql(string tableQuoted, string where);

        /// <summary>UPDATE of at most @chunk rows that match <paramref name="where"/>.</summary>
        protected abstract string ChunkedUpdateSql(string tableQuoted, string setSql, string where);

        /// <summary>The value written into a NOT NULL date/time column, or null when the type cannot be masked.</summary>
        protected abstract object? DateMaskValue(string type);

        /// <summary>Engine types grouped by kind (all lower case, as the metadata query returns them).</summary>
        protected abstract bool IsStringType(string type);
        protected abstract bool IsDateType(string type);
        protected abstract bool IsNumberType(string type);

        /// <summary>Converts the stored external key to the lookup column's type; null when the type is not supported.</summary>
        protected abstract object? ConvertKey(string value, ColMeta keyColumn, out bool typeSupported);

        // ------------------------------------------------------------------ plans

        private sealed class MaskPlan
        {
            public string SetSql { get; init; } = "";
            public string NeedsMaskingPredicate { get; init; } = "";
            public List<(string Name, object Value)> Parameters { get; } = new();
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

        protected static string TableKey(string schema, string table) => $"{schema}.{table}".ToLowerInvariant();

        private static PermanentErasureException Perm(string message) => new(message);

        // ------------------------------------------------------------------ public API

        public async Task<ErasureExecutionResult> ExecuteAsync(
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

            await using var conn = CreateConnection(connectionString);
            await conn.OpenAsync(ct);

            // 1) Live metadata of every mapped table.
            var tableMeta = new Dictionary<string, Dictionary<string, ColMeta>>();
            foreach (var t in mappings.Select(m => (m.SchemaName, m.TableName)).Distinct())
            {
                var key = TableKey(t.SchemaName, t.TableName);
                if (tableMeta.ContainsKey(key)) continue;

                var cols = await LoadColumnsAsync(conn, t.SchemaName, t.TableName, commandTimeoutSeconds, ct);
                if (cols.Count == 0)
                    throw Perm($"Table '{t.SchemaName}.{t.TableName}' was not found or is not accessible.");
                tableMeta[key] = cols;
            }

            // 2) Plans (all validation happens here, before any change), delete plans in FK order.
            var plans = BuildPlans(mappings, tableMeta);
            plans = await OrderPlansAsync(conn, plans, commandTimeoutSeconds, ct);

            int matched = 0, affected = 0;
            var verified = true;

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

                // Real verification: is anything left?
                foreach (var plan in plans)
                {
                    if (await CountAsync(conn, plan, lookup, commandTimeoutSeconds, ct) > 0)
                        verified = false;
                }
            }

            return new ErasureExecutionResult(matched, affected, verified);
        }

        // ------------------------------------------------------------------ planning

        private List<GroupPlan> BuildPlans(
            IReadOnlyList<SchemaFieldMapping> mappings,
            Dictionary<string, Dictionary<string, ColMeta>> tableMeta)
        {
            var plans = new List<GroupPlan>();

            // One table + one lookup key = one plan (one DELETE or one UPDATE).
            var groups = mappings.GroupBy(m =>
                $"{TableKey(m.SchemaName, m.TableName)}|{m.LookupKeyColumn.ToLowerInvariant()}");

            foreach (var g in groups)
            {
                var first = g.First();
                var cols = tableMeta[TableKey(first.SchemaName, first.TableName)];

                if (string.IsNullOrWhiteSpace(first.LookupKeyColumn))
                    throw Perm($"No lookup key column is set for {first.SchemaName}.{first.TableName}.");
                if (!cols.TryGetValue(first.LookupKeyColumn, out var keyMeta))
                    throw Perm($"Lookup column '{first.LookupKeyColumn}' was not found in {first.SchemaName}.{first.TableName}.");

                // Fail before any change when the key type is not supported.
                ConvertKey("0", keyMeta, out var keySupported);
                if (!keySupported)
                    throw Perm($"Lookup column type '{keyMeta.TypeName}' is not supported.");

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
                    var index = 0;
                    foreach (var m in g)
                    {
                        if (!cols.TryGetValue(m.ColumnName, out var meta))
                            throw Perm($"Column '{m.ColumnName}' was not found in {m.SchemaName}.{m.TableName}.");

                        if (string.Equals(meta.Name, keyMeta.Name, StringComparison.OrdinalIgnoreCase))
                            throw Perm($"The lookup key column '{m.ColumnName}' cannot be masked. Map the table as Delete or choose another column.");

                        plan.Masks.Add(BuildMaskPlan(m, meta, index++));
                    }
                }

                plans.Add(plan);
            }

            return plans;
        }

        private MaskPlan NullPlan(string q) => new()
        {
            SetSql = $"{q} = NULL",
            NeedsMaskingPredicate = $"{q} IS NOT NULL"
        };

        private MaskPlan BuildMaskPlan(SchemaFieldMapping m, ColMeta meta, int index)
        {
            var q = Quote(meta.Name);
            var p = "@m" + index;
            var type = meta.TypeName.ToLowerInvariant();

            if (meta.IsGenerated || meta.IsAutoIncrement)
                throw Perm($"Column '{meta.Name}' is generated or auto-increment and cannot be masked.");

            var isString = IsStringType(type);
            var isDate = IsDateType(type);
            var isNumber = IsNumberType(type);

            // MySQL and PostgreSQL allow many NULLs in a UNIQUE index, so NULL is safe there.
            // A constant is not, so a non-null UNIQUE column only takes a row-unique token.
            var wantNull = m.ActionOnErase == ErasureActionType.Nullify || m.MaskStrategy == MaskStrategyType.Null;
            if (wantNull && meta.IsNullable)
                return NullPlan(q);

            if (meta.IsSingleColumnUnique && !isString)
            {
                if (meta.IsNullable) return NullPlan(q);
                throw Perm($"Column '{meta.Name}' has a UNIQUE index and type '{type}'. It cannot be masked safely. Map the table as Delete or exempt this column.");
            }

            if (isString)
            {
                var len = meta.MaxChars is null or <= 0 or > int.MaxValue ? int.MaxValue : (int)meta.MaxChars.Value;
                var needsToken = meta.IsSingleColumnUnique || m.MaskStrategy == MaskStrategyType.RowUniqueToken;

                if (needsToken)
                {
                    var tokenLen = Math.Min(len, MaxTokenLength);
                    if (tokenLen < TokenPrefix.Length)
                    {
                        if (meta.IsNullable) return NullPlan(q);
                        throw Perm($"Column '{meta.Name}' is too short ({len} characters) for a mask token.");
                    }

                    return new MaskPlan
                    {
                        SetSql = $"{q} = {RandomTokenSql(tokenLen)}",
                        NeedsMaskingPredicate =
                            $"({q} IS NOT NULL AND {q} <> '' AND NOT (LEFT({q}, {TokenPrefix.Length}) = '{TokenPrefix}' AND CHAR_LENGTH({q}) = {tokenLen}))"
                    };
                }

                if (m.MaskStrategy == MaskStrategyType.PartialMask)
                {
                    // Note: a partial mask keeps the last 4 characters (it is not a full erasure).
                    var masked = $"((CHAR_LENGTH({q}) <= 4 AND {q} = REPEAT('X', CHAR_LENGTH({q}))) OR (CHAR_LENGTH({q}) > 4 AND LEFT({q}, CHAR_LENGTH({q}) - 4) = REPEAT('X', CHAR_LENGTH({q}) - 4)))";
                    return new MaskPlan
                    {
                        SetSql = $"{q} = CASE WHEN CHAR_LENGTH({q}) > 4 THEN CONCAT(REPEAT('X', CHAR_LENGTH({q}) - 4), RIGHT({q}, 4)) ELSE REPEAT('X', CHAR_LENGTH({q})) END",
                        NeedsMaskingPredicate = $"({q} IS NOT NULL AND {q} <> '' AND NOT {masked})"
                    };
                }

                var constant = len < ConstantMask.Length ? ConstantMask[..Math.Max(len, 1)] : ConstantMask;
                var plan = new MaskPlan
                {
                    SetSql = $"{q} = {p}",
                    NeedsMaskingPredicate = $"({q} IS NOT NULL AND {q} <> '' AND {q} <> {p})"
                };
                plan.Parameters.Add((p, constant));
                return plan;
            }

            if (isDate)
            {
                if (meta.IsNullable) return NullPlan(q);

                var value = DateMaskValue(type)
                            ?? throw Perm($"Data type '{meta.TypeName}' of column '{meta.Name}' cannot be masked safely. Use Delete or exempt it.");
                var plan = new MaskPlan
                {
                    SetSql = $"{q} = {p}",
                    NeedsMaskingPredicate = $"({q} <> {p})"
                };
                plan.Parameters.Add((p, value));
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
                plan.Parameters.Add((p, 0));
                return plan;
            }

            // json, binary, uuid, boolean, arrays...: only NULL is safe.
            if (meta.IsNullable) return NullPlan(q);

            throw Perm($"Data type '{meta.TypeName}' of column '{meta.Name}' cannot be masked safely. Use Nullify (if the column allows NULL), Delete or exempt it.");
        }

        // Delete plans child-first (best effort). Mask plans first.
        private async Task<List<GroupPlan>> OrderPlansAsync(
            DbConnection conn, List<GroupPlan> plans, int timeout, CancellationToken ct)
        {
            var masks = plans.Where(p => !p.IsDelete).ToList();
            var deletes = plans.Where(p => p.IsDelete).ToList();
            if (deletes.Count < 2) return masks.Concat(deletes).ToList();

            List<(string Child, string Parent)> edges;
            try
            {
                edges = await LoadForeignKeysAsync(conn, timeout, ct);
            }
            catch (DbException)
            {
                edges = new(); // FK metadata not visible: the order is only an optimisation
            }

            var remaining = new List<GroupPlan>(deletes);
            var ordered = new List<GroupPlan>();
            while (remaining.Count > 0)
            {
                var next = remaining.FirstOrDefault(p =>
                    !remaining.Any(c => !ReferenceEquals(c, p) && edges.Contains((c.Key, p.Key))));

                if (next == null)
                {
                    ordered.AddRange(remaining); // cycle: keep as is
                    break;
                }

                ordered.Add(next);
                remaining.Remove(next);
            }

            return masks.Concat(ordered).ToList();
        }

        // ------------------------------------------------------------------ execution

        private static void AddParameter(DbCommand cmd, string name, object value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            cmd.Parameters.Add(p);
        }

        private void AddParameters(DbCommand cmd, GroupPlan plan, string lookup)
        {
            var key = ConvertKey(lookup, plan.KeyMeta, out _)
                      ?? throw Perm($"The stored identity key is not valid for the lookup column type '{plan.KeyMeta.TypeName}'.");
            AddParameter(cmd, "@k", key);
            foreach (var m in plan.Masks)
                foreach (var (name, value) in m.Parameters)
                    AddParameter(cmd, name, value);
        }

        private static string BuildWhere(GroupPlan plan)
        {
            var where = $"{plan.KeyColumnQuoted} = @k";
            if (!plan.IsDelete)
                where += " AND (" + string.Join(" OR ", plan.Masks.Select(m => m.NeedsMaskingPredicate)) + ")";
            return where;
        }

        private async Task<int> CountAsync(
            DbConnection conn, GroupPlan plan, string lookup, int timeout, CancellationToken ct)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {plan.TableQuoted} WHERE {BuildWhere(plan)}";
            cmd.CommandTimeout = timeout;
            AddParameters(cmd, plan, lookup);

            var result = await cmd.ExecuteScalarAsync(ct);
            var count = Convert.ToInt64(result ?? 0L, CultureInfo.InvariantCulture);
            return (int)Math.Min(count, int.MaxValue);
        }

        private async Task<int> RunPlanAsync(
            DbConnection conn, GroupPlan plan, string lookup, int matchedHint, int chunkSize,
            int timeout, Func<CancellationToken, Task<bool>> heartbeat, CancellationToken ct)
        {
            if (matchedHint == 0) return 0;

            var sql = plan.IsDelete
                ? ChunkedDeleteSql(plan.TableQuoted, BuildWhere(plan))
                : ChunkedUpdateSql(plan.TableQuoted, string.Join(", ", plan.Masks.Select(m => m.SetSql)), BuildWhere(plan));

            var total = 0;
            var maxIterations = (matchedHint / chunkSize) + 3; // never loop forever

            for (var i = 0; i < maxIterations; i++)
            {
                ct.ThrowIfCancellationRequested();

                int rows;
                await using (var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = sql;
                    cmd.CommandTimeout = timeout;
                    AddParameter(cmd, "@chunk", chunkSize);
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

        // ------------------------------------------------------------------ shared key conversion

        /// <summary>Integer, decimal and text keys, shared by both engines. The value is never cut short.</summary>
        protected static object? ConvertCommonKey(string value, string type, bool isText, out bool typeSupported)
        {
            var v = value.Trim();
            typeSupported = true;

            if (isText) return value;

            switch (type)
            {
                case "tinyint":
                case "smallint":
                case "mediumint":
                case "int":
                case "integer":
                    return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
                case "bigint":
                    return long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : null;
                case "decimal":
                case "numeric":
                    return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
            }

            typeSupported = false;
            return null;
        }
    }
}
