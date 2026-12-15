using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>
    /// One key found in a source for the principal. The real key is never sent to the browser: it travels
    /// inside CandidateToken (encrypted, valid for a short time) and comes back on confirm.
    /// </summary>
    public sealed record IdentityMatchCandidate(
        string MaskedKey,
        string CandidateToken,
        List<string> MatchedIn,
        bool LinkedToAnotherPrincipal);

    /// <summary>Identity discovery result for one source.</summary>
    public sealed record IdentitySourceResult(
        Guid DataSourceId,
        string SourceName,
        IdentityDiscoveryOutcome Outcome,
        string? ExistingMaskedKey,
        List<IdentityMatchCandidate> Candidates,
        List<string> Notes);

    public sealed record IdentityDiscoveryResponse(
        Guid DataPrincipalId,
        DateTime CheckedAtUtc,
        List<IdentitySourceResult> Sources);

    /// <summary>Links the key of one candidate (from a discovery result) to the principal.</summary>
    public sealed record ConfirmIdentityLinkRequest(string CandidateToken);

    /// <summary>One search: rows of Table where MatchColumn equals one of Values give a key in KeyColumn.</summary>
    public sealed record IdentityProbe(
        string SchemaName,
        string TableName,
        string KeyColumn,
        string MatchColumn,
        PersonalDataField Field,
        IReadOnlyList<object> Values,
        bool IgnoreCase);

    /// <summary>What the candidate token carries (encrypted).</summary>
    public sealed record IdentityCandidatePayload(Guid OrganizationId, Guid DataPrincipalId, Guid DataSourceId, string Key);
}
