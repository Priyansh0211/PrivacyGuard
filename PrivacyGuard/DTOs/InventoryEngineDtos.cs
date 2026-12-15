using System.Security.Cryptography;
using System.Text;
using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <param name="BaseConfidence">Confidence (0-99) from the column name alone, before data-type and value checks.</param>
    public sealed record ColumnSignal(
        string Label,
        SignalStrength Strength,
        bool IsSensitive,
        PersonalDataField Field,
        int BaseConfidence);

    public sealed record TableClassification(
        TableCategory Category,
        TableSensitivity Sensitivity,
        bool IsPossibleBackup,
        List<string> Reasons,
        List<string> PersonalColumns);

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

    /// <summary>Share of sampled values that looked like one kind of personal data.</summary>
    public sealed record PatternResult(PersonalDataField Field, string Label, double Ratio, int NonEmpty);

    /// <summary>A table as stored by the inventory scan (Step 2), reduced to what drift detection needs.</summary>
    public sealed record DriftTableInfo(
        string SchemaName,
        string TableName,
        TableCategory Category,
        ScopeDecision Decision,
        bool NeedsReReview,
        bool IsMissingInLatestScan,
        DateTime FirstSeenAtUtc);

    /// <summary>An Open suggestion (Step 3) that came up after the approval and is not mapped yet.</summary>
    public sealed record DriftSuggestionInfo(
        string SchemaName,
        string TableName,
        string ColumnName,
        PersonalDataField Field);

    /// <summary>One difference found by <see cref="SchemaDriftDetector"/>, before it is stored.</summary>
    public sealed record DriftCandidate(
        DriftKind Kind,
        DriftSeverity Severity,
        string SchemaName,
        string TableName,
        string? ColumnName,
        string Detail)
    {
        /// <summary>Same difference against the same approved version always gives the same value.</summary>
        public string Fingerprint(Guid versionId)
        {
            var text = $"{versionId:N}|{(int)Kind}|{SchemaName}|{TableName}|{ColumnName ?? string.Empty}".ToLowerInvariant();
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }
    }
}
