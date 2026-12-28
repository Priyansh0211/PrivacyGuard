using System.Globalization;
using System.Text.RegularExpressions;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Helpers
{
    /// <summary>Pure functions (no I/O): validation, normalising and in-chunk de-duplication.</summary>
    public static class IngestionRowValidator
    {
        private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
        private static readonly string[] AllowedClasses = { "adult", "child", "person_with_disability" };
        private static readonly string[] AllowedLocales = { "mr-IN", "en-IN", "hi-IN" };

        // Indian records write dates day first (15/08/2004, 15-08-2004, 15.08.2004). These are tried before the
        // general parser, which would read 05/10/2004 as 10 May (US order) and reject 15/08/2004.
        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd",
            "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy",
            "dd-MMM-yyyy", "d-MMM-yyyy", "dd MMM yyyy", "d MMM yyyy", "dd/MM/yy", "d/M/yy", "dd-MM-yy"
        };

        public static bool TryParseDate(string text, out DateTime date)
        {
            if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date))
                return true;
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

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

                // A wrong phone does not cost the whole row: the person is still loaded, without the phone.
                mobile = digits.Length == 10 ? digits : null;
            }

            DateTime? dob = null;
            if (dobRaw != null)
            {
                if (!TryParseDate(dobRaw, out var parsed)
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
                TempId = row.TempId,
                ExternalReferenceId = external,
                Email = email,
                FullName = name,
                FirstName = FirstNameOf(name),
                Mobile = mobile,
                ConsumerNo = consumerNo,
                DateOfBirth = dob,
                Class = cls,
                PreferredLocale = locale
            };
            return true;
        }

        /// <summary>
        /// First word of a name, lower case, without dots: "Rohan S." and "Rohan Sharma" both give "rohan".
        /// Must give the same result as the SQL expression in IngestionMainSql.DropOtherFirstNames.
        /// </summary>
        public static string? FirstNameOf(string? fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return null;
            var first = fullName.TrimStart(' ').Split(' ')[0].ToLowerInvariant().Replace(".", string.Empty);
            return first.Length == 0 ? null : first;
        }

        /// <summary>
        /// One output row per source record inside a chunk (a set-based UPDATE/INSERT must never see it twice).
        /// Rows with a key are the same record only when the key is the same. Two different keys with the same e-mail
        /// stay two rows (siblings with a parent's e-mail are two people); the merge sends such rows to review.
        /// Rows without a key are joined by e-mail. Later non-empty values win.
        /// </summary>
        public static List<CleanRow> Deduplicate(IEnumerable<CleanRow> rows)
        {
            var result = new List<CleanRow>();
            var byExternal = new Dictionary<string, CleanRow>(StringComparer.OrdinalIgnoreCase);
            var byEmail = new Dictionary<string, CleanRow>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                CleanRow? target = null;
                if (row.ExternalReferenceId != null)
                {
                    if (byExternal.TryGetValue(row.ExternalReferenceId, out var e)) target = e;
                }
                else if (row.Email != null && byEmail.TryGetValue(row.Email, out var m))
                {
                    target = m;
                }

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
                    target.FirstName = row.FirstName ?? target.FirstName;
                    target.Mobile = row.Mobile ?? target.Mobile;
                    target.ConsumerNo = row.ConsumerNo ?? target.ConsumerNo;
                    target.DateOfBirth = row.DateOfBirth ?? target.DateOfBirth;
                    target.Class = row.Class ?? target.Class;
                    target.PreferredLocale = row.PreferredLocale ?? target.PreferredLocale;
                }

                if (target.ExternalReferenceId != null) byExternal[target.ExternalReferenceId] = target;
                else if (target.Email != null) byEmail[target.Email] = target;
            }

            return result;
        }
    }
}
