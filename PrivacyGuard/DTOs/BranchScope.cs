namespace PrivacyGuard.DTOs
{
    // Which branches (org units) a signed-in staff member may see.
    // UnitIds == null: the whole organisation (SuperAdmin, SystemAdmin, Admin, DPO).
    // Otherwise the person's own unit and every unit below it. An empty list means "no branch": nothing is shown.
    public sealed class BranchScope
    {
        public static readonly BranchScope WholeOrganization = new(null);

        public BranchScope(IEnumerable<Guid>? unitIds)
        {
            UnitIds = unitIds?.Distinct().OrderBy(id => id).ToList();
        }

        // A List (not a set) so EF Core can turn "UnitIds.Contains(x)" into SQL.
        public List<Guid>? UnitIds { get; }

        public bool IsWholeOrganization => UnitIds == null;

        public bool Allows(Guid? orgUnitId) =>
            UnitIds == null || (orgUnitId.HasValue && UnitIds.Contains(orgUnitId.Value));

        // Same text for the same set of units, for cache keys.
        public string CacheKey => UnitIds == null ? "all" : "units:" + string.Join(",", UnitIds);
    }
}
