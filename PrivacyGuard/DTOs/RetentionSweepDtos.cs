namespace PrivacyGuard.DTOs
{
    /// <summary>A principal of one organization (no personal data).</summary>
    public sealed record PrincipalRef(Guid OrganizationId, Guid DataPrincipalId);

    /// <summary>What one run of the external retention sweep did (Step 10).</summary>
    public sealed record RetentionSweepRunResult(int Checked, int JobsCreated, int AutoApproved, int Blocked, int Skipped);
}
