using System.Text;

namespace PrivacyGuard.Services.Inventory
{
    /// <summary>
    /// Minimal RFC 4180 CSV writer and reader for the mapping export/import. Cells that Excel
    /// would run as a formula (=, +, -, @, tab, CR) are prefixed with an apostrophe on export,
    /// and the apostrophe is removed again on import.
    /// </summary>
    public static class CsvUtil
    {
        private static readonly char[] FormulaStarts = { '=', '+', '-', '@', '\t', '\r' };

        public static string Cell(string? value)
        {
            var v = value ?? string.Empty;
            if (v.Length > 0 && FormulaStarts.Contains(v[0]))
                v = "'" + v;

            var needsQuotes = v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 || v.StartsWith(' ') || v.EndsWith(' ');
            return needsQuotes ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        public static string Row(IEnumerable<string?> cells) => string.Join(",", cells.Select(Cell));

        /// <summary>UTF-8 with BOM, so Excel shows Hindi and other non-Latin text correctly.</summary>
        public static byte[] ToBytes(StringBuilder sb)
        {
            var preamble = Encoding.UTF8.GetPreamble();
            var body = Encoding.UTF8.GetBytes(sb.ToString());
            var result = new byte[preamble.Length + body.Length];
            preamble.CopyTo(result, 0);
            body.CopyTo(result, preamble.Length);
            return result;
        }

        /// <summary>Removes the apostrophe that Cell() added in front of formula-like text.</summary>
        public static string Unprotect(string value) =>
            value.Length > 1 && value[0] == '\'' && FormulaStarts.Contains(value[1]) ? value[1..] : value;

        /// <summary>Parses CSV text into rows of cells, with the 1-based line number each row started on.</summary>
        public static List<(int Line, List<string> Cells)> Parse(string text)
        {
            var rows = new List<(int, List<string>)>();
            if (text.Length > 0 && text[0] == '﻿')
                text = text[1..];

            var cells = new List<string>();
            var cell = new StringBuilder();
            var inQuotes = false;
            var line = 1;
            var rowStartLine = 1;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            cell.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        if (c == '\n') line++;
                        cell.Append(c);
                    }
                    continue;
                }

                switch (c)
                {
                    case '"' when cell.Length == 0:
                        inQuotes = true;
                        break;
                    case ',':
                        cells.Add(cell.ToString());
                        cell.Clear();
                        break;
                    case '\r':
                        break;
                    case '\n':
                        cells.Add(cell.ToString());
                        cell.Clear();
                        if (cells.Count > 1 || cells[0].Length > 0)
                            rows.Add((rowStartLine, cells));
                        cells = new List<string>();
                        line++;
                        rowStartLine = line;
                        break;
                    default:
                        cell.Append(c);
                        break;
                }
            }

            if (cell.Length > 0 || cells.Count > 0)
            {
                cells.Add(cell.ToString());
                if (cells.Count > 1 || cells[0].Length > 0)
                    rows.Add((rowStartLine, cells));
            }

            return rows;
        }
    }
}
