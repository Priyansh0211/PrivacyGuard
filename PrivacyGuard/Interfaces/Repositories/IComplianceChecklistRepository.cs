using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IComplianceChecklistRepository
    {
        // Checklist ke liye organization ke records ki ginti (sirf COUNT queries)
        Task<ComplianceChecklistCounts> GetCountsAsync(Guid organizationId);
    }
}
