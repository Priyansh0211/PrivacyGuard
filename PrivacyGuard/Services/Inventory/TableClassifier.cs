using PrivacyGuard.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services.Inventory
{
    public sealed record TableClassification(
        TableCategory Category,
        TableSensitivity Sensitivity,
        bool IsPossibleBackup,
        List<string> Reasons,
        List<string> PersonalColumns);

    /// <summary>
    /// Classifies every table of one data source from metadata only (names, types, foreign keys).
    ///
    ///   1. Direct personal: at least one strong personal column, or a weak one (bare "name")
    ///      in a table whose name is about people.
    ///   2. Linked personal: a foreign key to a personal table (followed through chains, e.g.
    ///      LoanFines -> Loans -> Members), or a column that looks like a person key (student_id).
    ///   3. Non-personal: neither.
    ///
    /// Pure and deterministic, so it is safe to call on every scan and easy to unit-test.
    /// </summary>
    public static class TableClassifier
    {
        private const int MaxLinkDepth = 5;
        private const int MaxColumnsInReason = 4;

        public static Dictionary<string, TableClassification> Classify(
            IReadOnlyList<SourceTable> tables,
            IReadOnlyList<SourceColumn> columns,
            IReadOnlyList<SourceForeignKey> foreignKeys)
        {
            var columnsByTable = columns
                .GroupBy(c => Key(c.SchemaName, c.TableName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var fksByTable = foreignKeys
                .GroupBy(f => Key(f.SchemaName, f.TableName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var results = new Dictionary<string, TableClassification>(StringComparer.OrdinalIgnoreCase);
            var draft = new Dictionary<string, Draft>(StringComparer.OrdinalIgnoreCase);

            // Pass 1: column signals.
            foreach (var table in tables)
            {
                var key = Key(table.SchemaName, table.TableName);
                var cols = columnsByTable.TryGetValue(key, out var c) ? c : new List<SourceColumn>();
                var personTable = PersonalDataDictionary.IsPersonTable(table.TableName);

                var d = new Draft { Table = table, Columns = cols };

                foreach (var col in cols)
                {
                    var signal = PersonalDataDictionary.MatchColumn(col.ColumnName);
                    if (signal == null) continue;
                    if (signal.Strength == SignalStrength.Weak && !personTable) continue;

                    d.PersonalColumns.Add($"{col.ColumnName} ({signal.Label})");
                    if (signal.IsSensitive) d.Sensitive = true;
                    if (signal.Strength == SignalStrength.Strong) d.HasStrong = true;
                    else d.HasWeakInPersonTable = true;
                }

                d.IsDirect = d.HasStrong || d.HasWeakInPersonTable;
                draft[key] = d;
            }

            // Pass 2: follow foreign keys to personal tables, a few levels deep.
            var personal = new HashSet<string>(draft.Where(x => x.Value.IsDirect).Select(x => x.Key), StringComparer.OrdinalIgnoreCase);
            for (var depth = 0; depth < MaxLinkDepth; depth++)
            {
                var added = false;
                foreach (var (key, d) in draft)
                {
                    if (personal.Contains(key) || !fksByTable.TryGetValue(key, out var fks)) continue;

                    var link = fks.FirstOrDefault(f => personal.Contains(Key(f.RefSchemaName, f.RefTableName)));
                    if (link == null) continue;

                    d.LinkReason = $"{link.ColumnName} links to {link.RefTableName}";
                    personal.Add(key);
                    added = true;
                }
                if (!added) break;
            }

            // Pass 3: person-key columns without a declared foreign key (very common in older schemas).
            foreach (var d in draft.Values)
            {
                if (d.IsDirect || d.LinkReason != null) continue;
                // Skip the first column when possible: it is usually the table's own id (admission_id),
                // while the link to a person (student_id) comes later.
                var candidates = d.Columns.Where(c => PersonalDataDictionary.IsPersonKey(c.ColumnName)).ToList();
                var keyCol = candidates.FirstOrDefault(c => !ReferenceEquals(c, d.Columns[0])) ?? candidates.FirstOrDefault();
                if (keyCol != null)
                    d.LinkReason = $"{keyCol.ColumnName} looks like a person key";
            }

            foreach (var (key, d) in draft)
            {
                var reasons = new List<string>();
                TableCategory category;

                if (d.IsDirect)
                {
                    category = TableCategory.DirectPersonal;
                    var shown = d.PersonalColumns.Take(MaxColumnsInReason).ToList();
                    var more = d.PersonalColumns.Count - shown.Count;
                    reasons.Add("Personal columns: " + string.Join(", ", shown) + (more > 0 ? $" and {more} more" : string.Empty));
                }
                else if (d.LinkReason != null)
                {
                    category = TableCategory.LinkedPersonal;
                    reasons.Add(d.LinkReason);
                }
                else if (d.Columns.Count == 0)
                {
                    category = TableCategory.Unknown;
                    reasons.Add("No columns visible to the read-only login");
                }
                else
                {
                    category = TableCategory.NonPersonal;
                    reasons.Add("No personal columns or links to people found");
                }

                if (d.Sensitive)
                    reasons.Add("Contains sensitive data (ID, financial, health, caste/religion or biometric)");

                var backup = PersonalDataDictionary.IsBackupName(d.Table.TableName);
                if (backup)
                    reasons.Add("Name looks like a backup or old copy: check if it still holds personal data");

                if (string.Equals(d.Table.ObjectType, "View", StringComparison.OrdinalIgnoreCase))
                    reasons.Add("View: erasure must happen in its base tables");

                results[key] = new TableClassification(
                    category,
                    d.Sensitive ? TableSensitivity.High : TableSensitivity.Normal,
                    backup,
                    reasons,
                    d.PersonalColumns);
            }

            return results;
        }

        public static string Key(string schema, string table) => $"{schema}.{table}";

        private sealed class Draft
        {
            public SourceTable Table { get; init; } = default!;
            public List<SourceColumn> Columns { get; init; } = new();
            public List<string> PersonalColumns { get; } = new();
            public bool HasStrong { get; set; }
            public bool HasWeakInPersonTable { get; set; }
            public bool Sensitive { get; set; }
            public bool IsDirect { get; set; }
            public string? LinkReason { get; set; }
        }
    }
}
