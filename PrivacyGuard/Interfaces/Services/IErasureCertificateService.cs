using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Step 10: PDF evidence that an erasure or retention-sweep job ran, source by source, with the row counts
    /// and the re-count verification. ContentHash depends only on the job's stored facts, so downloading the
    /// certificate again later gives the same hash (anyone can check it was not edited).
    /// </summary>
    public interface IErasureCertificateService
    {
        /// <summary>Throws when the job is not an erasure / retention sweep or has not finished.</summary>
        Task<ErasureCertificateFile> BuildAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default);
    }
}
