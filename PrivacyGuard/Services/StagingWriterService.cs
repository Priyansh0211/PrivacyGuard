using PrivacyGuard.Data;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Thread 1. RAM channel -> staging database, with SqlBulkCopy inside one transaction per chunk.
    /// A chunk is either fully on disk or not at all; only then is its PersistedTask completed (and the sender may answer 202).
    /// </summary>
    public sealed class StagingWriterService : BackgroundService
    {
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IIngestionStagingRepository _staging;
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<StagingWriterService> _logger;

        public StagingWriterService(IChunkIngestionPipeline pipeline, IIngestionStagingRepository staging, IngestionRuntime runtime,
            ILogger<StagingWriterService> logger)
        {
            _pipeline = pipeline;
            _staging = staging;
            _runtime = runtime;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                while (!_runtime.Ready)
                {
                    if (!_runtime.Options.Enabled) return;
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }

                await foreach (var chunk in _pipeline.Reader.ReadAllAsync(stoppingToken))
                {
                    await PersistWithRetryAsync(chunk, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down.
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Staging writer stopped unexpectedly.");
            }
            finally
            {
                // Senders still waiting get an error and will retry: nothing was acknowledged, nothing is lost.
                while (_pipeline.Reader.TryRead(out var pending))
                    pending.MarkFailed(new OperationCanceledException("The server is shutting down; resend this chunk."));
            }
        }

        private async Task PersistWithRetryAsync(IngestionChunk chunk, CancellationToken ct)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var outcome = await _staging.SaveChunkAsync(chunk, ct);
                    if (outcome == StagedChunkOutcome.AlreadyStaged)
                        _logger.LogInformation("Chunk {ChunkId} was already staged; treating the repeat as done.", chunk.ChunkId);
                    chunk.MarkPersisted();
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    chunk.MarkFailed(new OperationCanceledException("The server is shutting down; resend this chunk."));
                    throw;
                }
                catch (IngestionPermanentException ex)
                {
                    chunk.MarkFailed(ex);
                    return;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    _logger.LogWarning(ex, "Staging write failed for chunk {ChunkId} (attempt {Attempt}). Retrying.", chunk.ChunkId, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Staging write failed for chunk {ChunkId}.", chunk.ChunkId);
                    chunk.MarkFailed(ex);
                    return;
                }
            }
        }
    }
}
