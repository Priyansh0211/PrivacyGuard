using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>Step 9: every hour, deletes DSAR exports older than DsarExport:RetentionDays (default 7).</summary>
    public class DsarExportCleanupBackgroundService : BackgroundService
    {
        private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<DsarExportCleanupBackgroundService> _logger;

        public DsarExportCleanupBackgroundService(
            IServiceScopeFactory scopeFactory,
            ILogger<DsarExportCleanupBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<IDsarExportService>();
                    var removed = service.DeleteExpired();
                    if (removed > 0)
                        _logger.LogInformation("Deleted {Count} expired DSAR export(s).", removed);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while deleting expired DSAR exports.");
                }

                await Task.Delay(CleanupInterval, stoppingToken);
            }
        }
    }
}
