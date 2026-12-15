using PrivacyGuard.Models;

namespace PrivacyGuard.Connectors
{
    internal static class ConnectorText
    {
        public static string Str(object? value) =>
            value is null or DBNull ? string.Empty : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>One sampled value as text; long values are cut (pattern checks ignore anything over 100 characters).</summary>
        public static string? SampleText(object? value)
        {
            if (value is null or DBNull or byte[]) return null;
            var s = value is DateTime dt
                ? dt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            return s is { Length: > 101 } ? s[..101] : s;
        }

        public static async Task<Dictionary<string, List<string?>>> ReadSampleAsync(
            System.Data.Common.DbDataReader reader, IReadOnlyList<string> columnNames, CancellationToken cancellationToken)
        {
            var result = columnNames.ToDictionary(c => c, _ => new List<string?>(), StringComparer.OrdinalIgnoreCase);
            while (await reader.ReadAsync(cancellationToken))
            {
                for (var i = 0; i < columnNames.Count; i++)
                {
                    object? value;
                    try
                    {
                        value = reader.GetValue(i);
                    }
                    catch (Exception)
                    {
                        value = null; // a type the driver cannot read as an object (rare); skip it
                    }
                    result[columnNames[i]].Add(SampleText(value));
                }
            }
            return result;
        }

        private const int MaxExportValueLength = 4000;

        /// <summary>One database value as export text (DSAR): ISO dates, invariant numbers, binary described only.</summary>
        public static string? ExportValue(object? value)
        {
            var text = value switch
            {
                null or DBNull => null,
                byte[] bytes => $"[binary, {bytes.Length} bytes]",
                DateTime dt => dt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset dto => dto.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
            return text is { Length: > MaxExportValueLength } ? text[..MaxExportValueLength] + "...[cut]" : text;
        }

        /// <summary>Reads every row into column-name -> export text (DSAR).</summary>
        public static async Task<List<Dictionary<string, string?>>> ReadRowsAsync(System.Data.Common.DbDataReader reader, CancellationToken cancellationToken)
        {
            var rows = new List<Dictionary<string, string?>>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = ExportValue(reader.IsDBNull(i) ? null : reader.GetValue(i));
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>Reads the first column of every row as invariant text, skipping NULLs (identity linking).</summary>
        public static async Task<List<string>> ReadKeysAsync(System.Data.Common.DbDataReader reader, CancellationToken cancellationToken)
        {
            var keys = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.IsDBNull(0)) continue;
                var text = Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(text)) keys.Add(text.Trim());
            }
            return keys;
        }

        public static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        public static long? ToRowCount(object? value)
        {
            if (value is null or DBNull) return null;
            var n = Convert.ToDouble(value);
            return n < 0 ? null : (long)n; // PostgreSQL reports -1 for tables never analysed
        }

        public static string ShortVersion(string version)
        {
            var firstLine = version.Split('\n')[0].Trim();
            return firstLine.Length > 100 ? firstLine[..100] : firstLine;
        }
    }
}
