

namespace PrivacyGuard.DTOs
{
    public record LinkPrincipalIdentityRequest(
        Guid DataPrincipalId,
        Guid DataSourceId,
        string ExternalKey);

    public record PrincipalIdentityMapResponse(
        Guid Id,
        Guid OrganizationId,
        Guid DataPrincipalId,
        Guid DataSourceId,
        string? DataSourceName,
        string ExternalKeyHmacHash,
        string MaskedExternalKey,
        DateTime CreatedAtUtc);

    public record ResolvedPrincipalIdentity(
        Guid MapId,
        Guid DataPrincipalId,
        Guid DataSourceId,
        string ExternalKeyHmacHash);
}
