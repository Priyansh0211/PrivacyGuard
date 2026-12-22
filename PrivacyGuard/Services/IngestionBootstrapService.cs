using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Prepares everything the pipeline needs and flips <see cref="IngestionRuntime.Ready"/>.
    /// Keeps retrying (the DBA may apply the EF migration after the app started) and never stops the host from starting.
    /// </summary>
    public sealed class IngestionBootstrapService : BackgroundService
    {
        private readonly IngestionRuntime _runtime;
        private readonly IIngestionSchemaRepository _schema;
        private readonly ILogger<IngestionBootstrapService> _logger;

        public IngestionBootstrapService(IngestionRuntime runtime, IIngestionSchemaRepository schema, ILogger<IngestionBootstrapService> logger)
        {
            _runtime = runtime;
            _schema = schema;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_runtime.Options.Enabled)
            {
                _runtime.MarkNotReady("Ingestion is switched off (Ingestion:Enabled = false).");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PrepareAsync(stoppingToken);
                    _runtime.MarkReady();
                    _logger.LogInformation("Ingestion pipeline is ready (staging database prepared, main database checked).");
                    return;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _runtime.MarkNotReady(ex.Message);
                    _logger.LogError(ex, "Ingestion is not ready yet: {Reason}. Retrying in 30 seconds.", ex.Message);
                }

                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }

        private async Task PrepareAsync(CancellationToken ct)
        {
            await _schema.EnsureStagingDatabaseAsync(ct);
            await _schema.ApplyStagingSchemaAsync(ct);

            // Crash recovery: chunks that were being processed when the server stopped go back to Pending.
            // The merge is idempotent, so processing such a chunk again creates no duplicates.
            if (_runtime.Options.ResetProcessingOnStartup)
            {
                var n = await _schema.ResetProcessingChunksAsync(ct);
                if (n > 0) _logger.LogWarning("Crash recovery: {Count} chunk(s) put back to Pending.", n);
            }

            if (!await _schema.IsMainDatabaseReadyAsync(ct))
                throw new InvalidOperationException(
                    "The main database is not prepared for ingestion. Apply the EF migration (dotnet ef database update) " +
                    "that adds ProviderCredentials, IngestionJobRecords and the DataPrincipals e-mail / mobile indexes.");

            await _schema.EnsureMainSequenceAsync(ct);
        }
    }
}
