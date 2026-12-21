using System.Text.RegularExpressions;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Helpers
{
    /// <summary>
    /// Column- and table-name rules used by the inventory classifier (Step 2) and, later, the
    /// column suggestion engine (Step 3). Names are first normalised to snake_case, so
    /// "MobileNo", "mobile_no" and "MOBILE_NO" all become "mobile_no".
    ///
    /// To add a rule: add one entry to ColumnRules. Order matters: the first match wins.
    /// </summary>
    public static class PersonalDataDictionary
    {
        // NonBacktracking: match time grows only with input length, so these patterns can never hang.
        // No timeout is needed. A short timeout fired falsely on slow or busy machines and under the
        // debugger, and the RegexMatchTimeoutException failed the whole Table Inventory scan.
        private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
        private static readonly TimeSpan NoTimeout = Regex.InfiniteMatchTimeout;

        /// <summary>Longer than any SQL Server (128), MySQL (64) or PostgreSQL (63) identifier.</summary>
        private const int MaxNameLength = 256;

        private static Regex Token(string body) => new($"(^|_)({body})(_|$)", Opts, NoTimeout);

        private static readonly (Regex Pattern, ColumnSignal Signal)[] ColumnRules =
        {
            // ---- Sensitive: government IDs ----
            (Token(@"aadhaa?r|adhaar|aadhar_?no|uid_?no|uidai"), new ColumnSignal("Aadhaar", SignalStrength.Strong, true, PersonalDataField.Aadhaar, 90)),
            (Token(@"pan_?(no|number|card|id)|pan"), new ColumnSignal("PAN", SignalStrength.Strong, true, PersonalDataField.Pan, 85)),
            (Token(@"passport(_?no|_?number)?"), new ColumnSignal("Passport", SignalStrength.Strong, true, PersonalDataField.Passport, 88)),
            (Token(@"voter_?id|epic_?no"), new ColumnSignal("Voter ID", SignalStrength.Strong, true, PersonalDataField.VoterId, 88)),
            (Token(@"driving_?licen[cs]e(_?no)?|dl_?no"), new ColumnSignal("Driving licence", SignalStrength.Strong, true, PersonalDataField.DrivingLicence, 85)),
            (Token(@"ration_?card(_?no)?|abha(_?(no|id|number))?"), new ColumnSignal("Govt ID", SignalStrength.Strong, true, PersonalDataField.OtherGovtId, 82)),

            // ---- Sensitive: financial ----
            (Token(@"acc(ount)?_?(no|num|number)|bank_?acc(ount)?(_?no)?|iban"), new ColumnSignal("Bank account", SignalStrength.Strong, true, PersonalDataField.BankAccount, 88)),
            (Token(@"ifsc(_?code)?|micr(_?code)?"), new ColumnSignal("Bank IFSC", SignalStrength.Strong, true, PersonalDataField.BankIfsc, 92)),
            (Token(@"upi(_?id)?|vpa"), new ColumnSignal("UPI ID", SignalStrength.Strong, true, PersonalDataField.Upi, 88)),
            (Token(@"(credit|debit)_?card(_?(no|number))?|card_?cvv|cvv"), new ColumnSignal("Payment card", SignalStrength.Strong, true, PersonalDataField.PaymentCard, 90)),

            // ---- Sensitive: health ----
            (Token(@"diagnosis|disease|blood_?(group|type)|prescription|medication|medicines?|allerg(y|ies)|symptoms?|icd_?code|treatment|medical_?history|health_?(condition|status)|disabilit(y|ies)|pregnan\w*|vaccinations?"),
                new ColumnSignal("Health", SignalStrength.Strong, true, PersonalDataField.Health, 80)),

            // ---- Sensitive: caste, religion, biometric ----
            (Token(@"caste|sub_?caste|religion|tribe"), new ColumnSignal("Caste or religion", SignalStrength.Strong, true, PersonalDataField.CasteOrReligion, 90)),
            (Token(@"fingerprint|biometric|face_?(image|template)|thumb_?impression|iris"), new ColumnSignal("Biometric", SignalStrength.Strong, true, PersonalDataField.Biometric, 88)),

            // ---- Contact ----
            (Token(@"e_?mail(_?(id|address))?|mail_?id"), new ColumnSignal("Email", SignalStrength.Strong, false, PersonalDataField.Email, 90)),
            (Token(@"phone(_?(no|num|number))?|mobile(_?(no|num|number))?|mob(_?no)?|cell(_?no)?|contact_?(no|num|number)|whatsapp(_?no)?|tel(ephone)?(_?no)?|landline"),
                new ColumnSignal("Phone", SignalStrength.Strong, false, PersonalDataField.Phone, 88)),
            (Token(@"address(_?line_?\d)?|addr\d?|street|pin_?code|pincode|zip(_?code)?|postal_?code|house_?no|locality"),
                new ColumnSignal("Address", SignalStrength.Strong, false, PersonalDataField.Address, 82)),

            // ---- Identity ----
            (Token(@"dob|birth(_?(date|dt|day|year))?|date_?of_?birth|birthday"), new ColumnSignal("Date of birth", SignalStrength.Strong, false, PersonalDataField.DateOfBirth, 92)),
            (Token(@"(father|mother|guardian|spouse|husband|wife|parent)s?_?name"), new ColumnSignal("Guardian name", SignalStrength.Strong, false, PersonalDataField.GuardianName, 90)),
            (Token(@"first_?name|last_?name|middle_?name|full_?name|surname|given_?name|(student|patient|member|employee|emp|holder|candidate|applicant|resident|customer|user|person|staff|beneficiary)_?name"),
                new ColumnSignal("Person name", SignalStrength.Strong, false, PersonalDataField.PersonName, 90)),

            // ---- Weak: personal only when the table is about people ----
            (new Regex(@"^(name|nm)$", Opts, NoTimeout), new ColumnSignal("Name", SignalStrength.Weak, false, PersonalDataField.PersonName, 80)),
            (Token(@"gender|sex"), new ColumnSignal("Gender", SignalStrength.Weak, false, PersonalDataField.Gender, 85)),
            (Token(@"photo(graph)?|profile_?(pic|image|photo)|signature(_?image)?"), new ColumnSignal("Photo or signature", SignalStrength.Weak, false, PersonalDataField.Photo, 75)),
            (Token(@"age"), new ColumnSignal("Age", SignalStrength.Weak, false, PersonalDataField.Age, 70)),
        };

        /// <summary>Columns that are not personal even though a rule would match (ip_address, file_name ...).</summary>
        private static readonly Regex FalsePositive = new(
            @"(^|_)(ip|mac|web|url|server|host|email_template|file|table|column|course|book|room|product|item|company|org|department|dept|branch|college|school|hospital|ward|bank|city|state|country|hostel|office|campus|building|venue|vendor|supplier|warehouse|site|event|program|programme|scheme)_?(address|name|addr)(_|$)",
            Opts, NoTimeout);

        /// <summary>A column that identifies a person and links rows to them (used for "Linked personal").</summary>
        private static readonly Regex PersonKey = new(
            @"(^|_)((student|stud|patient|member|employee|emp|staff|user|customer|person|applicant|candidate|resident|guardian|principal|beneficiary|consumer|subscriber|citizen|faculty|teacher|alumni|visitor)_?(id|no|code|num|number|key)|roll_?no|enrol(l)?ment_?(no|number|id)?|admission_?(no|number|id)|registration_?(no|number)|reg_?no|uhid|mrn|ipd_?no|opd_?no|prn|library_?card_?(no|number|id)?|member_?card_?(no|id)?)(_|$)",
            Opts, NoTimeout);

        /// <summary>Table names that are about people. Makes weak signals (a bare "name") count.</summary>
        private static readonly Regex PersonTable = new(
            @"(^|_)(students?|studs?|patients?|members?|employees?|emps?|staffs?|users?|customers?|persons?|people|applicants?|candidates?|residents?|guardians?|parents?|contacts?|faculty|faculties|teachers?|alumni|visitors?|beneficiar(y|ies)|consumers?|subscribers?|doctors?|nurses?|admissions?|registrations?|profiles?|accounts?_?holders?)(_|$)",
            Opts, NoTimeout);

        private static readonly Regex MultiUnderscore = new("_+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, NoTimeout);

        /// <summary>Backups and old copies: personal data that is easy to forget during erasure.</summary>
        private static readonly Regex BackupTable = new(
            @"((^|_)(bak|backup|bkp|old|copy|tmp|temp|archive|archived|arch|dump|del|deleted)(_|$)|_\d{4}$|_\d{6,8}$|(^|_)(copy|backup)_?of(_|$))",
            Opts, NoTimeout);

        public static ColumnSignal? MatchColumn(string columnName)
        {
            var snake = ToSnake(columnName);
            if (snake.Length == 0 || FalsePositive.IsMatch(snake))
                return null;

            foreach (var (pattern, signal) in ColumnRules)
            {
                if (pattern.IsMatch(snake))
                    return signal;
            }
            return null;
        }

        public static bool IsPersonKey(string columnName) => PersonKey.IsMatch(ToSnake(columnName));

        public static bool IsPersonTable(string tableName) => PersonTable.IsMatch(ToSnake(tableName));

        public static bool IsBackupName(string tableName) => BackupTable.IsMatch(ToSnake(tableName));

        /// <summary>"StudentID" -> "student_id", "e-Mail Address" -> "e_mail_address", "DOB" -> "dob".</summary>
        public static string ToSnake(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            if (name.Length > MaxNameLength) name = name[..MaxNameLength];

            var sb = new System.Text.StringBuilder(name.Length + 8);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (char.IsUpper(c) && i > 0)
                    {
                        var prev = name[i - 1];
                        var nextIsLower = i + 1 < name.Length && char.IsLower(name[i + 1]);
                        // camelCase boundary, or end of an acronym: "StudentID" / "IDNumber"
                        if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower))
                            sb.Append('_');
                    }
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append('_');
                }
            }

            var collapsed = MultiUnderscore.Replace(sb.ToString(), "_");
            return collapsed.Trim('_');
        }
    }
}
