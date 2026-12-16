using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// File store: {DsarExport:StoragePath}/{organizationId}/{jobId}/{stepId}.bin, each file encrypted with
    /// Data Protection (purpose "Kavach.DsarExport.v1"). Folder names are GUIDs only, never names or keys.
    /// </summary>
    public sealed class DsarExportStore : IDsarExportStore
    {
        private const string ProtectorPurpose = "Kavach.DsarExport.v1";
        private readonly IDataProtector _protector;
        private readonly string _root;

        public DsarExportStore(IDataProtectionProvider dataProtectionProvider, IConfiguration configuration, IHostEnvironment environment)
        {
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
            var configured = configuration["DsarExport:StoragePath"];
            _root = Path.IsPathRooted(configured ?? string.Empty)
                ? configured!
                : Path.Combine(environment.ContentRootPath, configured ?? Path.Combine("App_Data", "DsarExports"));
        }

        private string JobFolder(Guid organizationId, Guid jobId) =>
            Path.Combine(_root, organizationId.ToString("N"), jobId.ToString("N"));

        public async Task SaveSourceAsync(Guid organizationId, Guid jobId, Guid stepId, DsarSourceExport export, CancellationToken cancellationToken = default)
        {
            var folder = JobFolder(organizationId, jobId);
            Directory.CreateDirectory(folder);

            var json = JsonSerializer.SerializeToUtf8Bytes(export);
            var encrypted = _protector.Protect(json);

            // Write to a temp file first, then move: a crash never leaves half a file behind.
            var target = Path.Combine(folder, stepId.ToString("N") + ".bin");
            var temp = target + ".tmp";
            await File.WriteAllBytesAsync(temp, encrypted, cancellationToken);
            File.Move(temp, target, overwrite: true);
        }

        public async Task<List<DsarSourceExport>> LoadJobAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default)
        {
            var folder = JobFolder(organizationId, jobId);
            var result = new List<DsarSourceExport>();
            if (!Directory.Exists(folder)) return result;

            foreach (var file in Directory.GetFiles(folder, "*.bin").OrderBy(f => f, StringComparer.Ordinal))
            {
                var encrypted = await File.ReadAllBytesAsync(file, cancellationToken);
                var json = _protector.Unprotect(encrypted);
                var export = JsonSerializer.Deserialize<DsarSourceExport>(json);
                if (export != null) result.Add(export);
            }

            return result.OrderBy(e => e.SourceName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public DateTime? GetSavedAtUtc(Guid organizationId, Guid jobId)
        {
            var folder = JobFolder(organizationId, jobId);
            if (!Directory.Exists(folder)) return null;
            var files = Directory.GetFiles(folder, "*.bin");
            return files.Length == 0 ? null : files.Max(File.GetLastWriteTimeUtc);
        }

        public int DeleteOlderThan(DateTime cutoffUtc)
        {
            if (!Directory.Exists(_root)) return 0;

            var removed = 0;
            foreach (var orgFolder in Directory.GetDirectories(_root))
            {
                foreach (var jobFolder in Directory.GetDirectories(orgFolder))
                {
                    var files = Directory.GetFiles(jobFolder);
                    var newest = files.Length == 0 ? Directory.GetLastWriteTimeUtc(jobFolder) : files.Max(File.GetLastWriteTimeUtc);
                    if (newest >= cutoffUtc) continue;

                    Directory.Delete(jobFolder, recursive: true);
                    removed++;
                }

                if (Directory.GetFileSystemEntries(orgFolder).Length == 0)
                    Directory.Delete(orgFolder);
            }

            return removed;
        }
    }
}
