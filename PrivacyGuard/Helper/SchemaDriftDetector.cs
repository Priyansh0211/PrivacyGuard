using System.Security.Cryptography;
using System.Text;
using PrivacyGuard.Connectors;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// Pure helper (no database, no network): compares the approved mapping snapshot with the live
    /// schema. Blocking = erasure on the approved version would fail or leave data behind.
    /// Warning = something new that a person should look at.
    /// </summary>
    public static class SchemaDriftDetector
    {
        private const int MaxColumnsListed = 8;

        public static List<DriftCandidate> Detect(
            MappingSnapshot approved,
            DateTime approvedAtUtc,
            IReadOnlyList<SourceColumn> liveColumns,
            IReadOnlyList<DriftTableInfo> tables,
            IReadOnlyList<DriftSuggestionInfo> newSuggestions)
        {
            var result = new List<DriftCandidate>();

            var liveByTable = liveColumns
                .GroupBy(c => MappingSnapshotBuilder.TableKey(c.SchemaName, c.TableName))
                .ToDictionary(
                    g => g.Key,
                    g => g.GroupBy(c => c.ColumnName.ToLowerInvariant()).ToDictionary(x => x.Key, x => x.First()));

            // 1. Things the approved mappings depend on.
            foreach (var group in approved.Mappings.GroupBy(m => MappingSnapshotBuilder.TableKey(m.SchemaName, m.TableName)))
            {
                var first = group.First();
                var name = $"{first.SchemaName}.{first.TableName}";

                if (!liveByTable.TryGetValue(group.Key, out var liveCols))
                {
                    var erasable = group.Count(m => !m.IsExemptFromErasure);
                    result.Add(new DriftCandidate(
                        DriftKind.ApprovedTableMissing,
                        erasable > 0 ? DriftSeverity.Blocking : DriftSeverity.Warning,
                        first.SchemaName, first.TableName, null,
                        $"{name} has {group.Count()} approved column mapping(s) but was not found in the source (dropped, renamed, or the login lost access)."));
                    continue;
                }

                foreach (var m in group)
                {
                    if (!liveCols.TryGetValue(m.ColumnName.ToLowerInvariant(), out var live))
                    {
                        result.Add(new DriftCandidate(
                            DriftKind.ApprovedColumnMissing,
                            m.IsExemptFromErasure ? DriftSeverity.Warning : DriftSeverity.Blocking,
                            m.SchemaName, m.TableName, m.ColumnName,
                            $"{name}.{m.ColumnName} is in the approved mappings ({ActionText(m)}) but was not found in the table."));
                        continue;
                    }

                    var was = m.DataType?.Trim() ?? string.Empty;
                    var now = live.DataType?.Trim() ?? string.Empty;
                    if (was.Length > 0 && now.Length > 0 && !string.Equals(was, now, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(new DriftCandidate(
                            DriftKind.ColumnTypeChanged, DriftSeverity.Warning,
                            m.SchemaName, m.TableName, m.ColumnName,
                            $"{name}.{m.ColumnName} was '{was}' when approved and is now '{now}'. Check that '{ActionText(m)}' still works."));
                    }
                }

                var keys = group
                    .Where(m => !m.IsExemptFromErasure && !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
                    .Select(m => m.LookupKeyColumn)
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var key in keys)
                {
                    if (liveCols.ContainsKey(key.ToLowerInvariant())) continue;
                    result.Add(new DriftCandidate(
                        DriftKind.LookupKeyMissing, DriftSeverity.Blocking,
                        first.SchemaName, first.TableName, key,
                        $"{name}: the lookup key column '{key}' no longer exists, so a person's rows cannot be found for erasure."));
                }
            }

            // 2. New or re-classified tables.
            var approvedTables = approved.Mappings
                .Select(m => MappingSnapshotBuilder.TableKey(m.SchemaName, m.TableName))
                .Concat(approved.Tables.Select(t => MappingSnapshotBuilder.TableKey(t.SchemaName, t.TableName)))
                .ToHashSet();
            var newTableKeys = new HashSet<string>();

            foreach (var t in tables)
            {
                var key = MappingSnapshotBuilder.TableKey(t.SchemaName, t.TableName);
                if (t.IsMissingInLatestScan || approvedTables.Contains(key)) continue;
                if (t.Decision == ScopeDecision.OutOfScope || t.FirstSeenAtUtc <= approvedAtUtc) continue;
                if (t.Category is not (TableCategory.DirectPersonal or TableCategory.LinkedPersonal)) continue;

                newTableKeys.Add(key);
                result.Add(new DriftCandidate(
                    DriftKind.NewPersonalTable, DriftSeverity.Warning,
                    t.SchemaName, t.TableName, null,
                    $"{t.SchemaName}.{t.TableName} appeared after the approval and looks like it holds personal data ({CategoryText(t.Category)}). It is not in the approved mappings."));
            }

            foreach (var t in tables)
            {
                var key = MappingSnapshotBuilder.TableKey(t.SchemaName, t.TableName);
                if (t.IsMissingInLatestScan || !t.NeedsReReview || newTableKeys.Contains(key)) continue;

                result.Add(new DriftCandidate(
                    DriftKind.TableNeedsReReview, DriftSeverity.Warning,
                    t.SchemaName, t.TableName, null,
                    $"{t.SchemaName}.{t.TableName} was decided earlier, but Kavach now classifies it as {CategoryText(t.Category)}. Review the scope decision."));
            }

            // 3. New personal-looking columns that nobody has mapped (one finding per table).
            var mappedColumns = approved.Mappings
                .Select(m => MappingSnapshotBuilder.ColumnKey(m.SchemaName, m.TableName, m.ColumnName))
                .ToHashSet();

            var unmapped = newSuggestions
                .Where(s => !newTableKeys.Contains(MappingSnapshotBuilder.TableKey(s.SchemaName, s.TableName))
                            && !mappedColumns.Contains(MappingSnapshotBuilder.ColumnKey(s.SchemaName, s.TableName, s.ColumnName)))
                .GroupBy(s => MappingSnapshotBuilder.TableKey(s.SchemaName, s.TableName));

            foreach (var group in unmapped)
            {
                var columns = group.OrderBy(s => s.ColumnName, StringComparer.OrdinalIgnoreCase).ToList();
                var first = columns[0];
                var listed = string.Join(", ", columns.Take(MaxColumnsListed).Select(c => $"{c.ColumnName} ({c.Field})"));
                if (columns.Count > MaxColumnsListed) listed += ", ...";

                result.Add(new DriftCandidate(
                    DriftKind.NewPersonalColumns, DriftSeverity.Warning,
                    first.SchemaName, first.TableName, null,
                    $"{first.SchemaName}.{first.TableName}: {columns.Count} column(s) found after the approval look like personal data and are not in the approved mappings: {listed}."));
            }

            return result
                .OrderByDescending(c => c.Severity)
                .ThenBy(c => c.SchemaName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.TableName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Kind)
                .ToList();
        }

        /// <summary>
        /// Step 6: only the differences that make an erasure fail or miss data, checked against the
        /// erasable mappings of the approved version and the live column list. Same kinds and wording as
        /// the blocking part of <see cref="Detect"/>, so the UI shows one consistent message.
        /// </summary>
        public static List<DriftCandidate> DetectErasureBlockers(
            IEnumerable<SchemaFieldMapping> erasableMappings,
            IReadOnlyList<SourceColumn> liveColumns)
        {
            var result = new List<DriftCandidate>();

            var liveByTable = liveColumns
                .GroupBy(c => MappingSnapshotBuilder.TableKey(c.SchemaName, c.TableName))
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(c => c.ColumnName.ToLowerInvariant()).ToHashSet());

            foreach (var group in erasableMappings
                         .Where(m => !m.IsExemptFromErasure)
                         .GroupBy(m => MappingSnapshotBuilder.TableKey(m.SchemaName, m.TableName)))
            {
                var first = group.First();
                var name = $"{first.SchemaName}.{first.TableName}";

                if (!liveByTable.TryGetValue(group.Key, out var liveCols))
                {
                    result.Add(new DriftCandidate(
                        DriftKind.ApprovedTableMissing, DriftSeverity.Blocking,
                        first.SchemaName, first.TableName, null,
                        $"{name} has {group.Count()} approved column mapping(s) but was not found in the source (dropped, renamed, or the login lost access)."));
                    continue;
                }

                foreach (var m in group)
                {
                    if (liveCols.Contains(m.ColumnName.ToLowerInvariant())) continue;
                    result.Add(new DriftCandidate(
                        DriftKind.ApprovedColumnMissing, DriftSeverity.Blocking,
                        m.SchemaName, m.TableName, m.ColumnName,
                        $"{name}.{m.ColumnName} is in the approved mappings ({m.ActionOnErase}) but was not found in the table."));
                }

                var keys = group
                    .Where(m => !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
                    .Select(m => m.LookupKeyColumn)
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var key in keys)
                {
                    if (liveCols.Contains(key.ToLowerInvariant())) continue;
                    result.Add(new DriftCandidate(
                        DriftKind.LookupKeyMissing, DriftSeverity.Blocking,
                        first.SchemaName, first.TableName, key,
                        $"{name}: the lookup key column '{key}' no longer exists, so a person's rows cannot be found for erasure."));
                }
            }

            return result
                .OrderBy(c => c.SchemaName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.TableName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Kind)
                .ToList();
        }

        private static string ActionText(SnapshotMapping m) =>
            m.IsExemptFromErasure ? "kept on purpose" : m.ActionOnErase.ToString();

        private static string CategoryText(TableCategory c) => c switch
        {
            TableCategory.DirectPersonal => "direct personal data",
            TableCategory.LinkedPersonal => "linked to people",
            TableCategory.NonPersonal => "non-personal",
            _ => "unknown"
        };
    }
}
