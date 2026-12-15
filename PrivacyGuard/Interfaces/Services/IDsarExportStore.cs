using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Keeps the exported personal data of a DSAR job until it expires. Everything is encrypted at rest
    /// (ASP.NET Data Protection); nothing is written in plain text.
    /// </summary>
    public interface IDsarExportStore
    {
        Task SaveSourceAsync(Guid organizationId, Guid jobId, Guid stepId, DsarSourceExport export, CancellationToken cancellationToken = default);

        /// <summary>All saved sources of a job; empty when nothing is stored or it has expired.</summary>
        Task<List<DsarSourceExport>> LoadJobAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default);

        /// <summary>Deletes jobs whose files are older than the cut-off. Returns how many jobs were removed.</summary>
        int DeleteOlderThan(DateTime cutoffUtc);

        /// <summary>When the newest file of the job was written; null when nothing is stored.</summary>
        DateTime? GetSavedAtUtc(Guid organizationId, Guid jobId);
    }
}
