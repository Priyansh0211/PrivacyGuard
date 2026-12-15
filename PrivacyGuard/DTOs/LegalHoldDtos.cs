

namespace PrivacyGuard.DTOs
{
    public record PlaceLegalHoldRequest(
        Guid DataPrincipalId,
        Guid? DataSourceId,
        string Reason,
        string? CaseReference);

    public record LegalHoldResponse(
        Guid Id,
        Guid OrganizationId,
        Guid DataPrincipalId,
        Guid? DataSourceId,
        string Reason,
        string? CaseReference,
        Guid? PlacedByUserId,
        DateTime PlacedAtUtc,
        Guid? ReleasedByUserId,
        DateTime? ReleasedAtUtc,
        bool IsActive);
}
