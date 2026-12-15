using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// One-time job: when ConnectorSecurity:RehashIdentityKeysOnStartup is true, recomputes every identity link's
    /// hash with the current secret before the app starts serving. Needed once after the secret is set or changed.
    /// Safe to run again (it only rewrites hashes that differ). Turn the flag off afterwards.
    /// </summary>
    public sealed class IdentityKeyRehashStartupService : IHostedService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<IdentityKeyRehashStartupService> _logger;

        public IdentityKeyRehashStartupService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<IdentityKeyRehashStartupService> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (!(_configuration.GetValue<bool?>("ConnectorSecurity:RehashIdentityKeysOnStartup") ?? false))
                return;

            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IPrincipalIdentityMapService>();

            _logger.LogInformation("Rehashing identity links with the current secret...");
            var (checkedCount, updatedCount) = await service.RehashAllAsync(cancellationToken);
            _logger.LogWarning(
                "Identity link rehash finished: {Checked} checked, {Updated} updated. Set ConnectorSecurity:RehashIdentityKeysOnStartup to false now.",
                checkedCount, updatedCount);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
