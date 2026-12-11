using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivacyGuard.Interfaces.Repositories;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PrivacyGuard.Services
{
    public class ReportCleanupBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ReportCleanupBackgroundService> _logger;

        // Har 1 ghante mein expired reports cleanup chalega
        private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

        public ReportCleanupBackgroundService(
            IServiceScopeFactory scopeFactory,
            IWebHostEnvironment env,
            ILogger<ReportCleanupBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _env = env;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await CleanupExpiredReportsAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error occurred while cleaning up expired report files.");
                }

                await Task.Delay(CleanupInterval, stoppingToken);
            }
        }

        private async Task CleanupExpiredReportsAsync(CancellationToken stoppingToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var reportRepo = scope.ServiceProvider.GetRequiredService<IReportRepository>();

            var now = DateTime.UtcNow;
            var expiredReports = await reportRepo.GetExpiredReportsAsync(now);

            var webRootPath = string.IsNullOrEmpty(_env.WebRootPath)
                ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
                : _env.WebRootPath;

            var reportsFolder = Path.Combine(webRootPath, "Reports");

            
            if (expiredReports.Any())
            {
                foreach (var report in expiredReports)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    if (!string.IsNullOrWhiteSpace(report.FilePath))
                    {
                        var cleanRelativePath = report.FilePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                        var fullPath = Path.Combine(webRootPath, cleanRelativePath);

                        if (File.Exists(fullPath))
                        {
                            File.Delete(fullPath);
                        }
                    }
                }

                await reportRepo.DeleteExpiredReportsAsync(expiredReports);
                _logger.LogInformation("Deleted {Count} expired report records and files.", expiredReports.Count);
            }

            
            if (Directory.Exists(reportsFolder))
            {
                var cutoffUtc = now.AddHours(-24);
                foreach (var file in Directory.GetFiles(reportsFolder))
                {
                    if (File.GetCreationTimeUtc(file) <= cutoffUtc)
                    {
                        File.Delete(file);
                    }
                }
            }
        }
    }
}