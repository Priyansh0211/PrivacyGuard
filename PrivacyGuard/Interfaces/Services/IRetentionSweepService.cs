using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Step 10: retention reaches the external sources. A retention policy anonymizes the person inside Kavach;
    /// this service then creates a RetentionSweep compliance job for every source where the person is linked,
    /// so their rows there are masked or deleted by the same safe pipeline as an erasure request.
    /// </summary>
    public interface IRetentionSweepService
    {
        /// <summary>One organization, or all when organizationId is null. At most RetentionSweep:MaxPerRun principals.</summary>
        Task<RetentionSweepRunResult> QueueExternalSweepsAsync(Guid? organizationId, CancellationToken cancellationToken = default);
    }
}
