using Microsoft.AspNetCore.DataProtection;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Thread 2. Claims one pending chunk, validates it, upserts the valid rows into DataPrincipals in one set-based
    /// transaction, and only after that commit removes the chunk from staging. Safe to run as several instances.
    /// </summary>
    public sealed class StagingReaderService : BackgroundService
    {
        private readonly IngestionRuntime _runtime;
        private readonly IIngestionStagingRepository _staging;
        private readonly IIngestionMergeRepository _merge;
        private readonly IIngestionJobService _jobs;
        private readonly IIdentityKeyHasher _keyHasher;
        private readonly IDataProtector _keyProtector;
        private readonly ILogger<StagingReaderService> _logger;

        public StagingReaderService(IngestionRuntime runtime, IIngestionStagingRepository staging, IIngestionMergeRepository merge,
            IIngestionJobService jobs, IIdentityKeyHasher keyHasher, IDataProtectionProvider dataProtectionProvider,
            ILogger<StagingReaderService> logger)
        {
            _runtime = runtime;
            _staging = staging;
            _merge = merge;
            _jobs = jobs;
            _keyHasher = keyHasher;
            _keyProtector = dataProtectionProvider.CreateProtector(PrincipalIdentityMapService.ProtectorPurpose);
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

                var lastSweep = DateTime.MinValue;
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        if (DateTime.UtcNow - lastSweep > TimeSpan.FromSeconds(60))
                        {
                            await SweepAsync(stoppingToken);
                            lastSweep = DateTime.UtcNow;
                        }

                        var claim = await _staging.ClaimNextChunkAsync(_runtime.Options.MaxChunkAttempts, stoppingToken);
                        if (claim == null)
                        {
                            await Task.Delay(_runtime.Options.ReaderIdleDelayMs, stoppingToken);
                            continue;
                        }

                        await ProcessClaimedAsync(claim, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Staging reader loop error.");
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down. A chunk that was mid-way stays "Processing" and is recovered on the next start.
            }
        }

        // ---------------------------------------------------------------- process

        private async Task ProcessClaimedAsync(IngestionChunkClaim claim, CancellationToken ct)
        {
            try
            {
                var staged = await _staging.ReadStagedRowsAsync(claim.ChunkId, ct);

                var valid = new List<CleanRow>(staged.Count);
                var failures = new List<(long TempId, string Message)>();
                foreach (var row in staged)
                {
                    if (IngestionRowValidator.TryClean(row, out var clean, out var error)) valid.Add(clean!);
                    else failures.Add((row.TempId, error ?? "Invalid row."));
                }

                var unique = IngestionRowValidator.Deduplicate(valid);

                // A Direct DB job knows its data source: the source key is then hashed and encrypted exactly like
                // PrincipalIdentityMap, so "same source + same key" is the same record and keys of different sources never mix.
                var job = await _jobs.GetJobAsync(claim.JobId, ct);
                var dataSourceId = job?.DataSourceId;
                if (dataSourceId.HasValue)
                {
                    foreach (var row in unique.Where(r => r.ExternalReferenceId != null))
                    {
                        row.KeyHash = _keyHasher.ComputeHash(claim.OrganizationId, dataSourceId.Value, row.ExternalReferenceId!);
                        row.EncryptedKey = _keyProtector.Protect(row.ExternalReferenceId!.Trim());
                    }
                }

                var inserted = 0;
                var updated = 0;
                if (unique.Count > 0)
                {
                    var result = await _merge.MergeAsync(claim.OrganizationId, claim.OrgUnitId, dataSourceId, unique, ct);
                    inserted = result.Inserted;
                    updated = result.Updated;
                    // Not loaded, kept in staging with the reason: someone links these by hand in Identity Links.
                    failures.AddRange(result.Review.Select(r => (r.TempId, "Review: " + r.Reason)));
                    if (result.Linked > 0)
                        _logger.LogInformation("Chunk {ChunkId}: {Linked} source key(s) linked to people.", claim.ChunkId, result.Linked);
                }

                // The main-database commit succeeded. Only now is the staged copy removed.
                await _staging.FinalizeChunkAsync(claim, failures, inserted, updated, ct);
                await _jobs.TryCompleteAsync(claim.JobId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Chunk {ChunkId} failed (attempt {Attempt}).", claim.ChunkId, claim.Attempts);
                await ReleaseAsync(claim, ex);
            }
        }

        private async Task ReleaseAsync(IngestionChunkClaim claim, Exception error)
        {
            try
            {
                var dead = claim.Attempts >= _runtime.Options.MaxChunkAttempts;
                await _staging.ReleaseChunkAsync(claim.ChunkId, dead, CancellationToken.None);
                if (dead)
                    await _jobs.FailJobAsync(claim.JobId, "A chunk failed too many times: " + error.Message, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not release chunk {ChunkId}. The stale-claim sweep will recover it.", claim.ChunkId);
            }
        }

        private async Task SweepAsync(CancellationToken ct)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-Math.Max(1, _runtime.Options.StaleClaimMinutes));
            var deadJobs = await _staging.SweepStaleChunksAsync(_runtime.Options.MaxChunkAttempts, cutoff, ct);
            foreach (var jobId in deadJobs)
                await _jobs.FailJobAsync(jobId, "A chunk could not be processed after repeated attempts.", ct);
        }
    }
}
