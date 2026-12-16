namespace PrivacyGuard.DTOs
{
    /// <summary>What one erasure run on one source did. Verified means a re-count found nothing left.</summary>
    public sealed record ErasureExecutionResult(int MatchedRows, int AffectedRows, bool Verified);

    /// <summary>A database error turned into a message that is safe to show (no host, login or SQL text).</summary>
    public sealed record ErasureFailureInfo(bool Permanent, string Message);
}
