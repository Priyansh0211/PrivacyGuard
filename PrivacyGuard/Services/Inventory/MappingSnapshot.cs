using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services.Inventory
{
    public sealed record SnapshotMapping(
        Guid MappingId,
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        string LookupKeyColumn,
        ErasureActionType ActionOnErase,
        MaskStrategyType MaskStrategy,
        bool IsExemptFromErasure,
        string? StatutoryRetentionBasis,
        PersonalDataField? CanonicalField,
        DataClassification? Classification,
        int? SuggestionConfidence);

    public sealed record SnapshotTable(
        string SchemaName,
        string TableName,
        string? LookupKeyColumn,
        bool LookupKeyConfirmed,
        TableSensitivity? Sensitivity);

    public sealed record MappingSnapshot(
        int FormatVersion,
        List<SnapshotMapping> Mappings,
        List<SnapshotTable> Tables);

    public sealed record MappingFieldChange(string Field, string From, string To);

    public sealed record MappingChangedColumn(string Column, List<MappingFieldChange> Changes);

    /// <summary>Difference between two snapshots, written so a DPO can read it.</summary>
    public sealed record MappingChangeSummary(
        bool IsFirstVersion,
        List<string> Added,
        List<string> Removed,
        List<MappingChangedColumn> Changed)
    {
        public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || Changed.Count > 0;
    }

    /// <summary>
    /// Pure helpers (no database): build a snapshot from live mappings, hash it, compare two of them,
    /// turn one back into SchemaFieldMapping objects for the erasure executors.
    /// </summary>
    public static class MappingSnapshotBuilder
    {
        public const int CurrentFormatVersion = 1;

        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = false,
            Converters = { new JsonStringEnumConverter() }
        };

        public static string ColumnKey(string schema, string table, string column) =>
            $"{schema}.{table}.{column}".ToLowerInvariant();

        public static string TableKey(string schema, string table) =>
            $"{schema}.{table}".ToLowerInvariant();

        public static MappingSnapshot Build(IEnumerable<SchemaFieldMapping> activeMappings, IEnumerable<TableScope> scopes)
        {
            var scopeByTable = scopes
                .GroupBy(s => TableKey(s.SchemaName, s.TableName))
                .ToDictionary(g => g.Key, g => g.First());

            var mappings = activeMappings
                .OrderBy(m => m.SchemaName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.TableName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.ColumnName, StringComparer.OrdinalIgnoreCase)
                .Select(m => new SnapshotMapping(
                    m.Id, m.SchemaName, m.TableName, m.ColumnName, m.DataType, m.LookupKeyColumn,
                    m.ActionOnErase, m.MaskStrategy, m.IsExemptFromErasure, m.StatutoryRetentionBasis,
                    m.CanonicalField, m.Classification, m.SuggestionConfidence))
                .ToList();

            var tables = mappings
                .Select(m => (m.SchemaName, m.TableName))
                .Distinct()
                .OrderBy(t => t.SchemaName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.TableName, StringComparer.OrdinalIgnoreCase)
                .Select(t =>
                {
                    scopeByTable.TryGetValue(TableKey(t.SchemaName, t.TableName), out var scope);
                    return new SnapshotTable(
                        t.SchemaName, t.TableName,
                        scope?.LookupKeyColumn, scope?.LookupKeyConfirmed ?? false,
                        scope?.Sensitivity);
                })
                .ToList();

            return new MappingSnapshot(CurrentFormatVersion, mappings, tables);
        }

        public static string Serialize(MappingSnapshot snapshot) => JsonSerializer.Serialize(snapshot, Json);

        public static MappingSnapshot Deserialize(string json) =>
            JsonSerializer.Deserialize<MappingSnapshot>(json, Json)
            ?? throw new InvalidOperationException("The saved mapping snapshot is empty.");

        /// <summary>
        /// Hash of what matters for erasure and review. Mapping ids and suggestion confidence are left out,
        /// so deleting and re-creating an identical mapping does not count as a change.
        /// </summary>
        public static string ComputeHash(MappingSnapshot snapshot)
        {
            var content = new
            {
                snapshot.FormatVersion,
                Mappings = snapshot.Mappings.Select(m => new
                {
                    m.SchemaName, m.TableName, m.ColumnName, m.DataType, m.LookupKeyColumn,
                    m.ActionOnErase, m.MaskStrategy, m.IsExemptFromErasure, m.StatutoryRetentionBasis,
                    m.CanonicalField, m.Classification
                }),
                Tables = snapshot.Tables
            };

            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content, Json));
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }

        public static MappingChangeSummary Diff(MappingSnapshot? previous, MappingSnapshot current)
        {
            if (previous == null)
            {
                return new MappingChangeSummary(
                    true,
                    current.Mappings.Select(Describe).ToList(),
                    new List<string>(),
                    new List<MappingChangedColumn>());
            }

            var before = previous.Mappings.ToDictionary(m => ColumnKey(m.SchemaName, m.TableName, m.ColumnName));
            var after = current.Mappings.ToDictionary(m => ColumnKey(m.SchemaName, m.TableName, m.ColumnName));

            var added = after.Where(kv => !before.ContainsKey(kv.Key)).Select(kv => Describe(kv.Value)).ToList();
            var removed = before.Where(kv => !after.ContainsKey(kv.Key)).Select(kv => Describe(kv.Value)).ToList();
            var changed = new List<MappingChangedColumn>();

            foreach (var (key, now) in after)
            {
                if (!before.TryGetValue(key, out var was)) continue;

                var changes = new List<MappingFieldChange>();
                void Compare(string field, object? a, object? b)
                {
                    var from = a?.ToString() ?? "(none)";
                    var to = b?.ToString() ?? "(none)";
                    if (!string.Equals(from, to, StringComparison.Ordinal))
                        changes.Add(new MappingFieldChange(field, from, to));
                }

                Compare("Action", was.ActionOnErase, now.ActionOnErase);
                Compare("Mask strategy", was.MaskStrategy, now.MaskStrategy);
                Compare("Lookup key", was.LookupKeyColumn, now.LookupKeyColumn);
                Compare("Kept on purpose", was.IsExemptFromErasure, now.IsExemptFromErasure);
                Compare("Retention basis", was.StatutoryRetentionBasis, now.StatutoryRetentionBasis);
                Compare("Data type", was.DataType, now.DataType);
                Compare("Personal data field", was.CanonicalField, now.CanonicalField);
                Compare("Classification", was.Classification, now.Classification);

                if (changes.Count > 0)
                    changed.Add(new MappingChangedColumn($"{now.SchemaName}.{now.TableName}.{now.ColumnName}", changes));
            }

            return new MappingChangeSummary(
                false,
                added.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                removed.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                changed.OrderBy(c => c.Column, StringComparer.OrdinalIgnoreCase).ToList());
        }

        /// <summary>
        /// Detached SchemaFieldMapping objects for the erasure executors, so they run on the approved
        /// snapshot without being changed. Nothing here is ever saved back.
        /// </summary>
        public static List<SchemaFieldMapping> ToMappings(
            MappingSnapshot snapshot, Guid organizationId, Guid dataSourceId) =>
            snapshot.Mappings.Select(m => new SchemaFieldMapping
            {
                Id = m.MappingId,
                OrganizationId = organizationId,
                DataSourceId = dataSourceId,
                SchemaName = m.SchemaName,
                TableName = m.TableName,
                ColumnName = m.ColumnName,
                DataType = m.DataType,
                LookupKeyColumn = m.LookupKeyColumn,
                ActionOnErase = m.ActionOnErase,
                MaskStrategy = m.MaskStrategy,
                IsExemptFromErasure = m.IsExemptFromErasure,
                StatutoryRetentionBasis = m.StatutoryRetentionBasis,
                CanonicalField = m.CanonicalField,
                Classification = m.Classification,
                SuggestionConfidence = m.SuggestionConfidence,
                IsActive = true
            }).ToList();

        private static string Describe(SnapshotMapping m)
        {
            var what = m.IsExemptFromErasure ? "kept (retention)" : m.ActionOnErase.ToString();
            return $"{m.SchemaName}.{m.TableName}.{m.ColumnName} → {what}";
        }
    }
}
