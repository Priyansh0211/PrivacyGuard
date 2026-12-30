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
                    var (contractAlerts, overdueAlerts) = await vendorService.RunScheduledGovernanceChecksAsync(stoppingToken);
                    if (contractAlerts > 0 || overdueAlerts > 0)
                    {
                        _logger.LogInformation(
                            "VendorGovernance scheduled checks generated {ContractAlerts} contract alerts and {OverdueAlerts} overdue review alerts.",
                            contractAlerts, overdueAlerts);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogError(ex, "Error in VendorContractAlertBackgroundService."); }

                await Task.Delay(TimeSpan.FromHours(12), stoppingToken);
            }
        }
    }
}