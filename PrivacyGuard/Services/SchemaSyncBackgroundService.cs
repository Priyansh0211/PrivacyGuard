using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.Helpers;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 5 worker: every few minutes it asks which data sources are due and syncs them one after the other
    /// (table inventory, column suggestions, drift check). Settings (appsettings.json, section "SchemaSync"):
    /// Enabled, PollIntervalMinutes, DefaultIntervalHours, MaxSourcesPerCycle, RunRetentionDays.
    /// Several servers can run this worker: each source is claimed by a lease, so only one syncs it.
    /// </summary>
    public class SchemaSyncBackgroundService : BackgroundService
    {
        private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<SchemaSyncBackgroundService> _logger;
        private readonly bool _enabled;
        private readonly TimeSpan _pollInterval;
        private readonly int _maxSourcesPerCycle;

        public SchemaSyncBackgroundService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<SchemaSyncBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _enabled = configuration.GetValue<bool?>("SchemaSync:Enabled") ?? true;
            _pollInterval = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue<int?>("SchemaSync:PollIntervalMinutes") ?? 5, 1, 60));
            _maxSourcesPerCycle = Math.Clamp(configuration.GetValue<int?>("SchemaSync:MaxSourcesPerCycle") ?? 5, 1, 50);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_enabled)
            {
                _logger.LogInformation("SchemaSyncBackgroundService is switched off (SchemaSync:Enabled = false).");
                return;
            }

            _logger.LogInformation("SchemaSyncBackgroundService started.");

            try
            {
                await Task.Delay(InitialDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunCycleAsync(stoppingToken);

                try
                {
                    await Task.Delay(_pollInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            _logger.LogInformation("SchemaSyncBackgroundService stopped.");
        }

        private async Task RunCycleAsync(CancellationToken stoppingToken)
        {
            List<DueSyncSource> due;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var sync = scope.ServiceProvider.GetRequiredService<ISchemaSyncService>();

                due = await sync.GetDueSourcesAsync(DateTime.UtcNow, _maxSourcesPerCycle, stoppingToken);
                await sync.PruneOldRunsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Schema sync could not look for due data sources.");
                return;
            }

            foreach (var source in due)
            {
                if (stoppingToken.IsCancellationRequested) return;

                // A new scope per source: its own DbContext, so one failing source cannot disturb the next.
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var sync = scope.ServiceProvider.GetRequiredService<ISchemaSyncService>();
                    var result = await sync.SyncAsync(
                        source.OrganizationId, source.DataSourceId, SyncTrigger.Scheduled, null, stoppingToken);

                    _logger.LogInformation(
                        "Schema sync of data source {DataSourceId} done: {Tables} tables, {NewTables} new, {Blocking} blocking and {Warnings} warning finding(s).",
                        source.DataSourceId, result.Run.TablesFound, result.Run.NewTables, result.Run.OpenBlocking, result.Run.OpenWarnings);
                }
                catch (SyncAlreadyRunningException)
                {
                    // Another server or a person got there first.
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // SyncAsync has already stored the failure on the run and the source; this is only the log line.
                    _logger.LogWarning("Scheduled schema sync of data source {DataSourceId} failed: {Reason}",
                        source.DataSourceId, ex is InvalidOperationException or KeyNotFoundException or ArgumentException
                            ? ex.Message
                            : ex.GetType().Name);
                }
            }
        }
    }
}
