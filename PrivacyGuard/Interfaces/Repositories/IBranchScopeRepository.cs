using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IBranchScopeRepository
    {
        // Found = the record exists in this organisation. UnitId = its data principal's org unit (null if none).
        Task<(bool Found, Guid? UnitId)> GetRecordUnitAsync(Guid organizationId, ScopedRecordKind kind, Guid id,
            CancellationToken cancellationToken = default);
    }
}
