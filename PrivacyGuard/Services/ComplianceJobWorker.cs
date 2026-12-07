using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    public class ComplianceJobWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<ComplianceJobWorker> _logger;
        private readonly string _workerId = $"kavach-worker-{Environment.MachineName}-{Guid.NewGuid():N}"[..36];

        public ComplianceJobWorker(
            IServiceScopeFactory scopeFactory,
            ILogger<ComplianceJobWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var jobService = scope.ServiceProvider.GetRequiredService<IComplianceJobService>();
                    await jobService.ProcessDueJobsAsync(_workerId, batchSize: 10, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while processing due compliance jobs.");
                }

                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }
}