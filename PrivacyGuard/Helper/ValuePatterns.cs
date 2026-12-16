using System.Globalization;
using System.Text.RegularExpressions;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// Recognises Indian personal-data formats in sampled values. Works on values held in memory
    /// for one call only: nothing here stores, logs or returns a value, only match ratios.
    /// </summary>
    public static class ValuePatterns
    {
        /// <summary>Fewer non-empty values than this and a ratio says nothing.</summary>
        public const int MinValuesForVerdict = 10;

        // NonBacktracking: linear-time matching, so a crafted value cannot hang the scan, and no
        // short timeout that fires falsely on a busy machine or under the debugger (values are
        // also capped at 100 characters before matching).
        private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
        private static readonly TimeSpan Timeout = Regex.InfiniteMatchTimeout;

        private static readonly Regex Email = new(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$", Opts, Timeout);
        private static readonly Regex Pan = new(@"^[A-Z]{5}[0-9]{4}[A-Z]$", Opts, Timeout);
        private static readonly Regex Ifsc = new(@"^[A-Z]{4}0[A-Z0-9]{6}$", Opts, Timeout);
        private static readonly Regex Upi = new(@"^[A-Za-z0-9.\-_]{2,256}@[A-Za-z]{2,64}$", Opts, Timeout);
        private static readonly Regex Passport = new(@"^[A-PR-WY][1-9][0-9]{5}[1-9]$", Opts, Timeout);
        private static readonly Regex VoterId = new(@"^[A-Z]{3}[0-9]{7}$", Opts, Timeout);
        private static readonly Regex Pincode = new(@"^[1-9][0-9]{5}$", Opts, Timeout);
        private static readonly Regex NonDigits = new(@"[^0-9]", Opts, Timeout);

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy/MM/dd",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd-MMM-yyyy", "dd MMM yyyy", "MM/dd/yyyy HH:mm:ss"
        };

        private sealed record Detector(PersonalDataField Field, string Label, Func<string, bool> Test);

        // Order matters for ties: the more specific format first.
        private static readonly Detector[] Detectors =
        {
            new(PersonalDataField.Email, "email addresses", v => Email.IsMatch(v)),
            new(PersonalDataField.Upi, "UPI IDs", v => Upi.IsMatch(v)), // handle after @ has no dot, unlike an email domain
            new(PersonalDataField.Aadhaar, "Aadhaar numbers", IsAadhaar),
            new(PersonalDataField.Phone, "Indian mobile numbers", IsIndianMobile),
            new(PersonalDataField.Pan, "PAN numbers", v => Pan.IsMatch(v.ToUpperInvariant())),
            new(PersonalDataField.BankIfsc, "IFSC codes", v => Ifsc.IsMatch(v.ToUpperInvariant())),
            new(PersonalDataField.Passport, "passport numbers", v => Passport.IsMatch(v.ToUpperInvariant())),
            new(PersonalDataField.VoterId, "voter ID numbers", v => VoterId.IsMatch(v.ToUpperInvariant())),
            new(PersonalDataField.PaymentCard, "card numbers", IsCardNumber),
            new(PersonalDataField.Address, "PIN codes", v => Pincode.IsMatch(v)),
            new(PersonalDataField.DateOfBirth, "birth dates", IsPlausibleBirthDate),
        };

        /// <summary>The detector with the highest match ratio, or null when nothing matched.</summary>
        public static PatternResult? Best(IReadOnlyList<string?> values)
        {
            var cleaned = values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!.Trim())
                .Where(v => v.Length <= 100)
                .ToList();

            if (cleaned.Count == 0)
                return null;

            PatternResult? best = null;
            foreach (var d in Detectors)
            {
                var hits = 0;
                foreach (var v in cleaned)
                {
                    try
                    {
                        if (d.Test(v)) hits++;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        // Treat a pathological value as a non-match.
                    }
                }

                var ratio = (double)hits / cleaned.Count;
                if (hits > 0 && (best == null || ratio > best.Ratio))
                    best = new PatternResult(d.Field, d.Label, ratio, cleaned.Count);
            }

            return best;
        }

        /// <summary>Ratio for one specific field, or null if Kavach has no value check for it.</summary>
        public static PatternResult? For(PersonalDataField field, IReadOnlyList<string?> values)
        {
            var detector = Detectors.FirstOrDefault(d => d.Field == field);
            if (detector == null)
                return null;

            var cleaned = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).ToList();
            if (cleaned.Count == 0)
                return new PatternResult(field, detector.Label, 0, 0);

            var hits = 0;
            foreach (var v in cleaned)
            {
                try
                {
                    if (v.Length <= 100 && detector.Test(v)) hits++;
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }
            return new PatternResult(field, detector.Label, (double)hits / cleaned.Count, cleaned.Count);
        }

        public static bool IsIndianMobile(string value)
        {
            var digits = NonDigits.Replace(value, string.Empty);
            if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
            else if (digits.Length == 11 && digits[0] == '0') digits = digits[1..];
            return digits.Length == 10 && digits[0] >= '6' && digits[0] <= '9' && value.Count(char.IsLetter) == 0;
        }

        public static bool IsAadhaar(string value)
        {
            if (value.Any(char.IsLetter)) return false;
            var digits = NonDigits.Replace(value, string.Empty);
            return digits.Length == 12 && digits[0] >= '2' && Verhoeff(digits);
        }

        public static bool IsCardNumber(string value)
        {
            if (value.Any(char.IsLetter)) return false;
            var digits = NonDigits.Replace(value, string.Empty);
            return digits.Length is >= 13 and <= 19 && Luhn(digits);
        }

        public static bool IsPlausibleBirthDate(string value)
        {
            if (!DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && !DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return false;

            var today = DateTime.UtcNow.Date;
            return date.Year >= 1900 && date <= today && date >= today.AddYears(-120);
        }

        // ---- Checksums ----

        private static readonly int[,] VerhoeffD =
        {
            {0,1,2,3,4,5,6,7,8,9},{1,2,3,4,0,6,7,8,9,5},{2,3,4,0,1,7,8,9,5,6},{3,4,0,1,2,8,9,5,6,7},{4,0,1,2,3,9,5,6,7,8},
            {5,9,8,7,6,0,4,3,2,1},{6,5,9,8,7,1,0,4,3,2},{7,6,5,9,8,2,1,0,4,3},{8,7,6,5,9,3,2,1,0,4},{9,8,7,6,5,4,3,2,1,0}
        };

        private static readonly int[,] VerhoeffP =
        {
            {0,1,2,3,4,5,6,7,8,9},{1,5,7,6,2,8,3,0,9,4},{5,8,0,3,7,9,6,1,4,2},{8,9,1,6,0,4,3,5,2,7},
            {9,4,5,3,1,2,6,8,7,0},{4,2,8,6,5,7,3,9,0,1},{2,7,9,3,8,0,6,4,1,5},{7,0,4,6,9,1,3,2,5,8}
        };

        /// <summary>Aadhaar's last digit is a Verhoeff check digit, so random 12-digit numbers rarely pass.</summary>
        public static bool Verhoeff(string digits)
        {
            var c = 0;
            for (var i = 0; i < digits.Length; i++)
            {
                var n = digits[digits.Length - 1 - i] - '0';
                c = VerhoeffD[c, VerhoeffP[i % 8, n]];
            }
            return c == 0;
        }

        public static bool Luhn(string digits)
        {
            var sum = 0;
            var alt = false;
            for (var i = digits.Length - 1; i >= 0; i--)
            {
                var n = digits[i] - '0';
                if (alt)
                {
                    n *= 2;
                    if (n > 9) n -= 9;
                }
                sum += n;
                alt = !alt;
            }
            return sum % 10 == 0;
        }
    }
}
