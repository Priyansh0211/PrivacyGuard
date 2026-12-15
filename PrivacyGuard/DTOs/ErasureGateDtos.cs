using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>One reason why erasure on the approved mapping version would fail or miss data.</summary>
    public sealed record ErasureGateIssue(
        ErasureGateIssueSource Source,
        DriftKind? Kind,
        string SchemaName,
        string TableName,
        string? ColumnName,
        string Detail);

    /// <summary>
    /// Result of the erasure safety gate (Step 6) for one data source and its approved mapping version.
    /// Allowed is false only when ErasureGate:Enforce is on and at least one issue was found.
    /// </summary>
    public sealed record ErasureGateResult(
        bool Allowed,
        string? BlockedReason,
        int ApprovedVersionNumber,
        List<ErasureGateIssue> Issues,
        List<string> Notes,
        bool LiveCheckRan,
        DateTime CheckedAtUtc);

    /// <summary>
    /// What the UI shows before a DPO starts an erasure: is this source ready, and if not, why.
    /// The same checks run again in the dry run and right before execution.
    /// </summary>
    public sealed record ErasureReadinessResponse(
        Guid DataSourceId,
        string SourceName,
        bool ApprovalRequired,
        bool Ready,
        int? ApprovedVersionNumber,
        string? BlockedReason,
        List<ErasureGateIssue> Issues,
        List<string> Notes,
        bool LiveCheckRan,
        DateTime CheckedAtUtc);
}
