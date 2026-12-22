using System.Globalization;

namespace PrivacyGuard.Helpers
{
    /// <summary>Direct DB checkpoint: the last read key as text, and back again.</summary>
    internal static class IngestionKeyCodec
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Encode(object key) => key switch
        {
            long l => "L:" + l.ToString(Inv),
            int i => "L:" + i.ToString(Inv),
            short s => "L:" + s.ToString(Inv),
            byte b => "L:" + b.ToString(Inv),
            decimal d => "M:" + d.ToString(Inv),
            Guid g => "G:" + g.ToString("D"),
            DateTime dt => "D:" + dt.ToString("O", Inv),
            string str => "S:" + str,
            _ => "S:" + (Convert.ToString(key, Inv) ?? string.Empty)
        };

        public static object Decode(string text)
        {
            var value = text.Length > 2 ? text.Substring(2) : string.Empty;
            return text[0] switch
            {
                'L' => long.Parse(value, Inv),
                'M' => decimal.Parse(value, Inv),
                'G' => Guid.Parse(value),
                'D' => DateTime.Parse(value, Inv, DateTimeStyles.RoundtripKind),
                _ => value
            };
        }

        public static string ToText(object value) => value switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", Inv),
            _ => Convert.ToString(value, Inv) ?? string.Empty
        };
    }
}
