using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Helpers
{
    // Reads a CSV of people into ingestion rows. Headers are matched loosely ("Enrollment No", "enrollment_no",
    // "ENROLLMENTNO" are the same). Pure: no database, no network.
    public sealed class CsvIngestionReader : IDisposable
    {
        // Header spellings Kavach understands, after removing everything but letters and digits.
        private static readonly string[] KeyHeaders =
        {
            "externalreferenceid", "externalref", "externalid", "sourcekey",
            "enrollmentno", "enrollmentnumber", "enrolmentno", "enrolmentnumber", "enrollment", "enrolment", "enrollmentid",
            "rollno", "rollnumber", "studentid", "studentno", "admissionno", "admissionnumber",
            "registrationno", "registrationnumber", "regno", "prn", "prnno",
            "employeeid", "empid", "employeeno", "staffid", "staffno", "facultyid"
        };
        private static readonly string[] NameHeaders = { "fullname", "name", "studentname", "employeename", "staffname", "candidatename" };
        private static readonly string[] EmailHeaders = { "email", "emailid", "emailaddress", "mail", "mailid" };
        private static readonly string[] PhoneHeaders = { "phone", "phonenumber", "phoneno", "mobile", "mobileno", "mobilenumber", "contact", "contactno", "contactnumber" };
        private static readonly string[] ConsumerHeaders = { "consumerno", "consumernumber" };
        private static readonly string[] DobHeaders = { "dob", "dateofbirth", "birthdate" };
        // "Class" can mean the person's DPDP class or a college class like "BSc II": see ClassIsStrict.
        private static readonly string[] StrictClassHeaders = { "principalclass", "dataprincipalclass", "personclass" };
        private static readonly string[] LooseClassHeaders = { "class" };
        private static readonly string[] LocaleHeaders = { "preferredlocale", "locale" };
        private static readonly string[] AllowedClasses = { "adult", "child", "person_with_disability" };

        private readonly StreamReader _text;
        private readonly CsvReader _csv;
        private readonly int[] _index = new int[8];
        private readonly bool _classIsStrict;

        public CsvColumnMap Columns { get; }
        public List<string> UnusedColumns { get; } = new();
        public int IgnoredClassValues { get; private set; }

        // Data row number as a spreadsheet shows it (header = row 1).
        public int RowNumber { get; private set; } = 1;

        public CsvIngestionReader(Stream stream, string? keyColumn)
        {
            _text = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            _csv = new CsvReader(_text, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                DetectDelimiter = true,          // Excel in some regions saves with ";"
                MissingFieldFound = null,
                BadDataFound = null,
                TrimOptions = TrimOptions.Trim
            });

            if (!_csv.Read() || !_csv.ReadHeader() || _csv.HeaderRecord == null || _csv.HeaderRecord.Length == 0)
                throw new InvalidDataException("The file is empty or has no header row.");

            var headers = _csv.HeaderRecord;
            var normal = headers.Select(Normalize).ToArray();
            var used = new HashSet<int>();

            int Find(IEnumerable<string> names)
            {
                foreach (var n in names)
                {
                    var i = Array.IndexOf(normal, n);
                    if (i >= 0 && !used.Contains(i)) { used.Add(i); return i; }
                }
                return -1;
            }

            int key;
            if (!string.IsNullOrWhiteSpace(keyColumn))
            {
                key = Array.IndexOf(normal, Normalize(keyColumn));
                if (key < 0)
                    throw new InvalidDataException($"The key column \"{keyColumn}\" is not in the file.");
                used.Add(key);
            }
            else key = Find(KeyHeaders);

            _index[0] = key;
            _index[1] = Find(NameHeaders);
            _index[2] = Find(EmailHeaders);
            _index[3] = Find(PhoneHeaders);
            _index[4] = Find(ConsumerHeaders);
            _index[5] = Find(DobHeaders);
            var strict = Find(StrictClassHeaders);
            _classIsStrict = strict >= 0;
            _index[6] = strict >= 0 ? strict : Find(LooseClassHeaders);
            _index[7] = Find(LocaleHeaders);

            string? H(int i) => i >= 0 ? headers[i] : null;
            Columns = new CsvColumnMap(H(_index[0]), H(_index[1]), H(_index[2]), H(_index[3]), H(_index[4]), H(_index[5]), H(_index[6]), H(_index[7]));

            for (var i = 0; i < headers.Length; i++)
                if (!used.Contains(i) && !string.IsNullOrWhiteSpace(headers[i]))
                    UnusedColumns.Add(headers[i]);
        }

        // Next data row, or null at the end of the file. Blank lines are skipped.
        public IngestionRow? Next()
        {
            while (_csv.Read())
            {
                RowNumber++;
                string? F(int i) => i >= 0 ? _csv.GetField(i) : null;

                var row = new IngestionRow
                {
                    ExternalReferenceId = F(_index[0]),
                    FullName = F(_index[1]),
                    Email = F(_index[2]),
                    PhoneNumber = F(_index[3]),
                    ConsumerNo = F(_index[4]),
                    DateOfBirth = F(_index[5]),
                    Class = F(_index[6]),
                    PreferredLocale = F(_index[7])
                };

                if (IsBlank(row)) continue;

                // A plain "Class" column with college values ("BSc II") is not the DPDP class: drop the value
                // instead of rejecting the person. A "PrincipalClass" column is checked strictly.
                if (!_classIsStrict && !string.IsNullOrWhiteSpace(row.Class)
                    && !AllowedClasses.Contains(row.Class.Trim().ToLowerInvariant()))
                {
                    row.Class = null;
                    IgnoredClassValues++;
                }

                return row;
            }
            return null;
        }

        public static string Normalize(string? header) =>
            new string((header ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        private static bool IsBlank(IngestionRow r) =>
            string.IsNullOrWhiteSpace(r.ExternalReferenceId) && string.IsNullOrWhiteSpace(r.FullName)
            && string.IsNullOrWhiteSpace(r.Email) && string.IsNullOrWhiteSpace(r.PhoneNumber)
            && string.IsNullOrWhiteSpace(r.ConsumerNo) && string.IsNullOrWhiteSpace(r.DateOfBirth);

        public void Dispose()
        {
            _csv.Dispose();
            _text.Dispose();
        }
    }
}
