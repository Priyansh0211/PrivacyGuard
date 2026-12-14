using System.Text.RegularExpressions;
using PrivacyGuard.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services.Inventory
{
    /// <summary>What the engine proposes for one column.</summary>
    public sealed record EngineSuggestion(
        SourceColumn Column,
        PersonalDataField Field,
        DataClassification Classification,
        int Confidence,
        ErasureActionType? Action,
        MaskStrategyType MaskStrategy,
        double? PatternMatchRatio,
        List<string> Reasons);

    /// <summary>Input for one in-scope table.</summary>
    public sealed record EngineTableInput(
        string SchemaName,
        string TableName,
        TableCategory Category,
        IReadOnlyList<SourceColumn> Columns,
        IReadOnlyList<SourceForeignKey> ForeignKeys,
        ISet<string> PersonalTableKeys,
        IReadOnlyDictionary<string, IReadOnlyList<string?>>? SampledValues);

    /// <summary>
    /// Turns one in-scope table into column suggestions. Confidence starts from the column-name
    /// rule (PersonalDataDictionary.BaseConfidence) and moves with evidence:
    ///   +8  sampled values confirm the field (80% or more match)
    ///   -35 sampled values contradict it (under 20% match)
    ///   -30 the data type makes no sense for the field (an email in a date column)
    /// A column with no name match can still be suggested from its values alone (e.g. "field7"
    /// full of Aadhaar numbers), starting at 70.
    /// Tiers: 90+ High (bulk-accept), 60-89 Medium (review), under 60 Low (possible).
    /// </summary>
    public static class ColumnSuggestionEngine
    {
        public const int HighThreshold = 90;
        public const int MediumThreshold = 60;

        private static readonly Regex FinancialTable = new(
            @"(^|_)(fees?|payments?|invoices?|bills?|billing|receipts?|tax|gst|salary|salaries|payroll|ledger|transactions?|refunds?)(_|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

        public static ConfidenceTier TierOf(int confidence) =>
            confidence >= HighThreshold ? ConfidenceTier.High
            : confidence >= MediumThreshold ? ConfidenceTier.Medium
            : ConfidenceTier.Low;

        public static List<EngineSuggestion> Suggest(EngineTableInput table)
        {
            var results = new List<EngineSuggestion>();
            var personTable = PersonalDataDictionary.IsPersonTable(table.TableName);
            var financial = FinancialTable.IsMatch(PersonalDataDictionary.ToSnake(table.TableName));
            var linkedTable = table.Category == TableCategory.LinkedPersonal;

            var fkByColumn = table.ForeignKeys
                .GroupBy(f => f.ColumnName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var col in table.Columns)
            {
                var reasons = new List<string>();
                IReadOnlyList<string?>? values = null;
                table.SampledValues?.TryGetValue(col.ColumnName, out values);

                // 1. Identifier: finds this person's rows.
                var identifier = IdentifierConfidence(col, table, fkByColumn, personTable, reasons);
                if (identifier > 0)
                {
                    ErasureActionType? action = null;
                    if (linkedTable)
                    {
                        action = ErasureActionType.Delete;
                        reasons.Add("Linked table: suggest deleting this person's rows");
                    }
                    else
                    {
                        reasons.Add("Use as the table's lookup key (not erased itself)");
                    }

                    results.Add(new EngineSuggestion(
                        col, PersonalDataField.PersonIdentifier, DataClassification.Identifier,
                        identifier, action, MaskStrategyType.None, null, reasons));
                    continue;
                }

                // 2. Column name rule.
                var signal = PersonalDataDictionary.MatchColumn(col.ColumnName);
                if (signal != null && signal.Strength == SignalStrength.Weak && !personTable)
                    signal = null;

                PersonalDataField field;
                bool sensitive;
                int confidence;
                double? ratio = null;

                if (signal != null)
                {
                    field = signal.Field;
                    sensitive = signal.IsSensitive;
                    confidence = signal.BaseConfidence;
                    reasons.Add($"Column name matches {signal.Label}");

                    // The only value check for Address is the PIN-code format: skip it for full addresses.
                    var checkable = field != PersonalDataField.Address
                        || Regex.IsMatch(PersonalDataDictionary.ToSnake(col.ColumnName), @"(^|_)(pin|pincode|zip|postal)", RegexOptions.CultureInvariant);

                    if (values != null && checkable)
                    {
                        var check = ValuePatterns.For(field, values);
                        if (check != null && check.NonEmpty >= ValuePatterns.MinValuesForVerdict)
                        {
                            ratio = check.Ratio;
                            var pct = (int)Math.Round(check.Ratio * 100);
                            if (check.Ratio >= 0.8)
                            {
                                confidence += 8;
                                reasons.Add($"{pct}% of sampled values look like {check.Label}");
                            }
                            else if (check.Ratio < 0.2)
                            {
                                confidence -= 35;
                                reasons.Add($"Only {pct}% of sampled values look like {check.Label}");
                            }
                        }
                    }
                }
                else
                {
                    // 3. No name match: values alone (only when there is enough evidence).
                    if (values == null) continue;
                    var best = ValuePatterns.Best(values);
                    if (best == null || best.NonEmpty < ValuePatterns.MinValuesForVerdict || best.Ratio < 0.8)
                        continue;
                    // PIN codes and dates alone are too common (order dates, branch PINs) without a name hint.
                    if (best.Field is PersonalDataField.Address or PersonalDataField.DateOfBirth)
                        continue;

                    field = best.Field;
                    sensitive = IsSensitiveField(field);
                    ratio = best.Ratio;
                    confidence = 70 + (int)Math.Round((best.Ratio - 0.8) * 100);
                    reasons.Add($"Name gives no hint, but {(int)Math.Round(best.Ratio * 100)}% of sampled values look like {best.Label}");
                }

                if (!TypeFits(field, col.DataType))
                {
                    confidence -= 30;
                    reasons.Add($"Data type '{col.DataType}' is unusual for {field}");
                }
                else if (field == PersonalDataField.DateOfBirth && IsDateType(col.DataType))
                {
                    confidence += 3;
                }

                if (financial)
                    reasons.Add("Financial record: tax or audit law may require keeping it. DPO to decide retention.");

                confidence = Math.Clamp(confidence, 5, 99);
                var (act, mask) = DefaultAction(field, sensitive, col);

                results.Add(new EngineSuggestion(
                    col, field, sensitive ? DataClassification.Sensitive : DataClassification.Personal,
                    confidence, act, mask, ratio, reasons));
            }

            return results;
        }

        /// <summary>The identifier with the highest confidence, used as the table's lookup key.</summary>
        public static string? BestLookupKey(IEnumerable<EngineSuggestion> suggestions) =>
            suggestions
                .Where(s => s.Classification == DataClassification.Identifier)
                .OrderByDescending(s => s.Confidence)
                .Select(s => s.Column.ColumnName)
                .FirstOrDefault();

        public static bool IsSensitiveField(PersonalDataField f) => f is
            PersonalDataField.Aadhaar or PersonalDataField.Pan or PersonalDataField.Passport or
            PersonalDataField.VoterId or PersonalDataField.DrivingLicence or PersonalDataField.OtherGovtId or
            PersonalDataField.BankAccount or PersonalDataField.BankIfsc or PersonalDataField.Upi or
            PersonalDataField.PaymentCard or PersonalDataField.Health or PersonalDataField.CasteOrReligion or
            PersonalDataField.Biometric;

        // ------------------------------------------------------------------------------------

        private static int IdentifierConfidence(
            SourceColumn col,
            EngineTableInput table,
            IReadOnlyDictionary<string, SourceForeignKey> fkByColumn,
            bool personTable,
            List<string> reasons)
        {
            if (fkByColumn.TryGetValue(col.ColumnName, out var fk)
                && table.PersonalTableKeys.Contains(TableClassifier.Key(fk.RefSchemaName, fk.RefTableName)))
            {
                reasons.Add($"Foreign key to {fk.RefTableName}.{fk.RefColumnName}");
                return 95;
            }

            if (PersonalDataDictionary.IsPersonKey(col.ColumnName))
            {
                reasons.Add("Column name looks like a person key");
                return 88;
            }

            // The id column of a table about people (Students.id, Members.member_id handled above).
            if (personTable && ReferenceEquals(col, table.Columns[0])
                && Regex.IsMatch(PersonalDataDictionary.ToSnake(col.ColumnName), @"(^|_)(id|no|code)$", RegexOptions.CultureInvariant))
            {
                reasons.Add("First id column of a table about people");
                return 70;
            }

            return 0;
        }

        private static (ErasureActionType? Action, MaskStrategyType Mask) DefaultAction(
            PersonalDataField field, bool sensitive, SourceColumn col)
        {
            var text = IsTextType(col.DataType);

            // Sensitive values and facts about a person (DOB, gender, age, photo) are best removed.
            if (sensitive || field is PersonalDataField.DateOfBirth or PersonalDataField.Gender
                                   or PersonalDataField.Age or PersonalDataField.Photo)
            {
                if (col.IsNullable)
                    return (ErasureActionType.Nullify, MaskStrategyType.None);
                return (ErasureActionType.Mask, text ? MaskStrategyType.RowUniqueToken : MaskStrategyType.TypeSafeConstant);
            }

            // Contact and name fields: a unique token keeps unique indexes and joins working.
            if (text)
                return (ErasureActionType.Mask, MaskStrategyType.RowUniqueToken);

            return col.IsNullable
                ? (ErasureActionType.Nullify, MaskStrategyType.None)
                : (ErasureActionType.Mask, MaskStrategyType.TypeSafeConstant);
        }

        private static bool TypeFits(PersonalDataField field, string dataType)
        {
            var t = dataType.ToLowerInvariant();
            var isBinary = t.Contains("binary") || t.Contains("blob") || t == "image" || t == "bytea";
            var isBool = t is "bit" or "bool" or "boolean";

            return field switch
            {
                PersonalDataField.Photo or PersonalDataField.Biometric => true,
                PersonalDataField.DateOfBirth => !isBinary && !isBool,
                PersonalDataField.Age => IsNumericType(t) || IsTextType(t),
                PersonalDataField.Phone or PersonalDataField.Aadhaar or PersonalDataField.BankAccount
                    or PersonalDataField.PaymentCard => IsTextType(t) || IsNumericType(t),
                _ => IsTextType(t)
            };
        }

        public static bool IsTextType(string dataType)
        {
            var t = dataType.ToLowerInvariant();
            return t.Contains("char") || t.Contains("text") || t is "string" or "citext" or "uniqueidentifier" or "uuid" or "enum" or "set" or "json" or "jsonb" or "xml";
        }

        public static bool IsNumericType(string dataType)
        {
            var t = dataType.ToLowerInvariant();
            return t.Contains("int") || t is "numeric" or "decimal" or "number" or "float" or "double" or "real" or "double precision" or "money";
        }

        public static bool IsDateType(string dataType)
        {
            var t = dataType.ToLowerInvariant();
            return t.Contains("date") || t.Contains("time");
        }
    }
}
