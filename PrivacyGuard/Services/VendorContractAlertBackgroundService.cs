using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    public class VendorContractAlertBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<VendorContractAlertBackgroundService> _logger;

        public VendorContractAlertBackgroundService(
            IServiceScopeFactory scopeFactory,
            ILogger<VendorContractAlertBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var vendorService = scope.ServiceProvider.GetRequiredService<IVendorGovernanceService>();
                    var alerts = await vendorService.ProcessContractRenewalAlertsAsync(stoppingToken);
                    if (alerts > 0)
                        _logger.LogInformation("VendorContractAlertBackgroundService generated {Count} renewal alerts.", alerts);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogError(ex, "Error in VendorContractAlertBackgroundService."); }

                await Task.Delay(TimeSpan.FromHours(12), stoppingToken);
            }
        }
    }
}