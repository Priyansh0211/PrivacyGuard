using System.Globalization;
using System.Text.RegularExpressions;

namespace PrivacyGuard.Ingestion
{
    /// <summary>A staged row as read back from the staging table.</summary>
    public sealed class StagedRow
    {
        public long TempId { get; set; }
        public string? ExternalReferenceId { get; set; }
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? ConsumerNo { get; set; }
        public string? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    /// <summary>A row that passed validation, already fitted to the DataPrincipals column rules.</summary>
    public sealed class CleanRow
    {
        public Guid PrincipalKey { get; set; } = Guid.NewGuid();
        public string? ExternalReferenceId { get; set; }
        public string? Email { get; set; }
        public string? FullName { get; set; }
        public string? Mobile { get; set; }
        public string? ConsumerNo { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    /// <summary>Pure functions (no I/O): validation, normalising and in-chunk de-duplication.</summary>
    public static class IngestionRowValidator
    {
        private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
        private static readonly string[] AllowedClasses = { "adult", "child", "person_with_disability" };
        private static readonly string[] AllowedLocales = { "mr-IN", "en-IN", "hi-IN" };

        private static string? Clean(string? value)
        {
            if (value == null) return null;
            var trimmed = value.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }

        public static bool TryClean(StagedRow row, out CleanRow? clean, out string? error)
        {
            clean = null;
            error = null;

            var external = Clean(row.ExternalReferenceId);
            var email = Clean(row.Email);
            var name = Clean(row.FullName);
            var phoneRaw = Clean(row.PhoneNumber);
            var consumerNo = Clean(row.ConsumerNo);
            var dobRaw = Clean(row.DateOfBirth);
            var cls = Clean(row.Class);
            var locale = Clean(row.PreferredLocale);

            if (external == null && email == null)
            {
                error = "Either Email or ExternalReferenceId is required.";
                return false;
            }

            if (external != null && external.Length > 100)
            {
                error = "ExternalReferenceId is longer than 100 characters.";
                return false;
            }

            if (email != null)
            {
                if (email.Length > 100 || !EmailPattern.IsMatch(email))
                {
                    error = "Email is invalid or longer than 100 characters.";
                    return false;
                }
                email = email.ToLowerInvariant();
            }

            if (name != null && name.Length > 150)
            {
                error = "FullName is longer than 150 characters.";
                return false;
            }

            if (consumerNo != null && consumerNo.Length > 50)
            {
                error = "ConsumerNo is longer than 50 characters.";
                return false;
            }

            string? mobile = null;
            if (phoneRaw != null)
            {
                var digits = new string(phoneRaw.Where(char.IsDigit).ToArray());
                if (digits.Length == 14 && digits.StartsWith("0091", StringComparison.Ordinal)) digits = digits.Substring(4);
                else if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits.Substring(2);
                else if (digits.Length == 11 && digits[0] == '0') digits = digits.Substring(1);

                if (digits.Length != 10)
                {
                    error = "Mobile number must be exactly 10 digits.";
                    return false;
                }
                mobile = digits;
            }

            DateTime? dob = null;
            if (dobRaw != null)
            {
                if (!DateTime.TryParse(dobRaw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    || parsed.Year < 1900 || parsed.Date > DateTime.UtcNow.Date)
                {
                    error = "Invalid Date of Birth.";
                    return false;
                }
                dob = parsed.Date;
            }

            if (cls != null)
            {
                cls = cls.ToLowerInvariant();
                if (!AllowedClasses.Contains(cls))
                {
                    error = "Class must be adult, child, or person_with_disability.";
                    return false;
                }
            }

            if (locale != null && !AllowedLocales.Contains(locale))
            {
                error = "Locale must be mr-IN, en-IN, or hi-IN.";
                return false;
            }

            clean = new CleanRow
            {
                ExternalReferenceId = external,
                Email = email,
                FullName = name,
                Mobile = mobile,
                ConsumerNo = consumerNo,
                DateOfBirth = dob,
                Class = cls,
                PreferredLocale = locale
            };
            return true;
        }

        /// <summary>
        /// One output row per person inside a chunk (a set-based UPDATE/INSERT must never see the same person twice).
        /// Two rows are the same person when they share an ExternalReferenceId or an Email; later non-empty values win.
        /// </summary>
        public static List<CleanRow> Deduplicate(IEnumerable<CleanRow> rows)
        {
            var result = new List<CleanRow>();
            var byExternal = new Dictionary<string, CleanRow>(StringComparer.OrdinalIgnoreCase);
            var byEmail = new Dictionary<string, CleanRow>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                CleanRow? target = null;
                if (row.ExternalReferenceId != null && byExternal.TryGetValue(row.ExternalReferenceId, out var e)) target = e;
                else if (row.Email != null && byEmail.TryGetValue(row.Email, out var m)) target = m;

                if (target == null)
                {
                    target = row;
                    result.Add(row);
                }
                else
                {
                    target.ExternalReferenceId = row.ExternalReferenceId ?? target.ExternalReferenceId;
                    target.Email = row.Email ?? target.Email;
                    target.FullName = row.FullName ?? target.FullName;
                    target.Mobile = row.Mobile ?? target.Mobile;
                    target.ConsumerNo = row.ConsumerNo ?? target.ConsumerNo;
                    target.DateOfBirth = row.DateOfBirth ?? target.DateOfBirth;
                    target.Class = row.Class ?? target.Class;
                    target.PreferredLocale = row.PreferredLocale ?? target.PreferredLocale;
                }

                if (target.ExternalReferenceId != null) byExternal[target.ExternalReferenceId] = target;
                if (target.Email != null) byEmail[target.Email] = target;
            }

            return result;
        }
    }
}
