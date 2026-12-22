using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IDirectDbIngestionService
    {
        /// <summary>
        /// Starts reading the people table of an approved data source in keyset pages of ChunkSize rows.
        /// Throws InvalidOperationException (safe to show) when the source cannot be used.
        /// </summary>
        Task<IngestionJobInfo> StartAsync(Guid organizationId, Guid dataSourceId, string? schemaName, string? tableName,
            Guid? orgUnitId, CancellationToken cancellationToken);
    }
}
