using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services;

public sealed class WithdrawalOrchestrationBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WithdrawalOrchestrationBackgroundService> _logger;

    public WithdrawalOrchestrationBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<WithdrawalOrchestrationBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var orchestrator = scope.ServiceProvider.GetRequiredService<IConsentWithdrawalOrchestrator>();
                int processed = await orchestrator.ProcessPendingDispatchesAsync(batchSize: 25, stoppingToken);

                if (processed > 0)
                {
                    _logger.LogInformation("Processed {Count} consent withdrawal webhook dispatch(es).", processed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in WithdrawalOrchestrationBackgroundService loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}