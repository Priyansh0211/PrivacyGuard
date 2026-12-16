namespace PrivacyGuard.DTOs
{
    /// <summary>The user's current org unit, read live from the database (the token may be older).</summary>
    public sealed record UserOrgUnitInfo(Guid? OrgUnitId, string? OrgUnitName);

    /// <summary>One org unit and its parent, used to walk the unit tree.</summary>
    public sealed record OrgUnitNode(Guid Id, Guid? ParentId);
}
