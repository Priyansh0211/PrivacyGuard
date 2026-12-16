using PrivacyGuard.DTOs;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Step 9: the right to access (DPDP). A DsarExport compliance job runs through the same dry run, DPO
    /// approval and worker as erasure; for each source this service reads the person's rows (read-only login,
    /// approved mapped columns only) and stores them encrypted. The DPO then downloads one ZIP.
    /// </summary>
    public interface IDsarExportService
    {
        /// <summary>Exports one source of the job. Never throws for source errors: the result says what happened.</summary>
        Task<DsarStepResult> ExportStepAsync(
            ComplianceJob job,
            ComplianceJobStep step,
            DataSourceConfig dataSource,
            IReadOnlyList<SchemaFieldMapping> mappings,
            int? mappingVersion,
            CancellationToken cancellationToken = default);

        /// <summary>The ZIP for a finished DsarExport job. Throws when the job is not ready or the export expired.</summary>
        Task<DsarExportFile> BuildDownloadAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default);

        /// <summary>Deletes exports older than DsarExport:RetentionDays. Returns how many jobs were removed.</summary>
        int DeleteExpired();
    }
}
