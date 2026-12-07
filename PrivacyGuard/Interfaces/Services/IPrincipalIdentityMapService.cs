namespace PrivacyGuard.Interfaces.Services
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

    public interface IPrincipalIdentityMapService
    {
        Task<PrincipalIdentityMapResponse> LinkAsync(
            Guid organizationId,
            LinkPrincipalIdentityRequest request,
            CancellationToken cancellationToken = default);

        Task<List<PrincipalIdentityMapResponse>> GetByPrincipalAsync(
            Guid dataPrincipalId,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<ResolvedPrincipalIdentity?> ResolveByExternalKeyAsync(
            Guid dataSourceId,
            Guid organizationId,
            string externalKey,
            CancellationToken cancellationToken = default);

        Task<string?> RevealExternalKeyAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);

        Task<bool> UnlinkAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default);
    }
}