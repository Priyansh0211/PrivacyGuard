using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    // The CSV channel of ingestion: the same staging, matching and identity rules as Direct DB and Webhook.
    public interface ICsvIngestionService
    {
        Task<CsvPreviewResponse> PreviewAsync(Guid organizationId, string fileName, Stream file, string? keyColumn,
            CancellationToken cancellationToken);

        Task<CsvIngestionStarted> StartAsync(Guid organizationId, Guid? orgUnitId, Guid? dataSourceId, string fileName,
            Stream file, string? keyColumn, CancellationToken cancellationToken);
    }
}
