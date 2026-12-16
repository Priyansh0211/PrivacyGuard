using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 9: DSAR access export. Reads only the DPO-approved mapped columns, only the person's rows
    /// (by the linked identity key), with the read-only discovery login. The result is stored encrypted
    /// and deleted after DsarExport:RetentionDays.
    /// </summary>
    public class DsarExportService : IDsarExportService
    {
        private readonly IComplianceJobRepository _jobRepository;
        private readonly IDataPrincipalRepository _principals;
        private readonly IPrincipalIdentityMapService _identityMaps;
        private readonly ISourceConnectionResolver _connectionResolver;
        private readonly IDsarExportStore _store;
        private readonly ILogger<DsarExportService> _logger;
        private readonly int _maxRowsPerTable;
        private readonly int _retentionDays;

        public DsarExportService(
            IComplianceJobRepository jobRepository,
            IDataPrincipalRepository principals,
            IPrincipalIdentityMapService identityMaps,
            ISourceConnectionResolver connectionResolver,
            IDsarExportStore store,
            IConfiguration configuration,
            ILogger<DsarExportService> logger)
        {
            _jobRepository = jobRepository;
            _principals = principals;
            _identityMaps = identityMaps;
            _connectionResolver = connectionResolver;
            _store = store;
            _logger = logger;
            _maxRowsPerTable = Math.Clamp(configuration.GetValue<int?>("DsarExport:MaxRowsPerTable") ?? 1000, 10, 50000);
            _retentionDays = Math.Clamp(configuration.GetValue<int?>("DsarExport:RetentionDays") ?? 7, 1, 90);
        }

        // ------------------------------------------------------------------ export one source

        public async Task<DsarStepResult> ExportStepAsync(
            ComplianceJob job,
            ComplianceJobStep step,
            DataSourceConfig dataSource,
            IReadOnlyList<SchemaFieldMapping> mappings,
            int? mappingVersion,
            CancellationToken cancellationToken = default)
        {
            if (!job.DataPrincipalId.HasValue)
                return new DsarStepResult(false, true, 0, "A DSAR export needs a data principal.");

            var export = new DsarSourceExport
            {
                DataSourceId = dataSource.Id,
                SourceName = dataSource.SourceName,
                DbType = dataSource.DbType.ToString(),
                MappingVersion = mappingVersion,
                ExportedAtUtc = DateTime.UtcNow
            };

            if (dataSource.DbType == DataSourceDbType.Internal)
            {
                var found = await ExportKavachRecordsAsync(job.OrganizationId, job.DataPrincipalId.Value, export, cancellationToken);
                if (!found)
                    return new DsarStepResult(false, true, 0, "The data principal no longer exists in Kavach.");
            }
            else
            {
                var failure = await ExportExternalSourceAsync(job, dataSource, mappings, export, cancellationToken);
                if (failure != null) return failure;
            }

            await _store.SaveSourceAsync(job.OrganizationId, job.Id, step.Id, export, cancellationToken);

            var rows = export.Tables.Sum(t => t.Rows.Count);
            return new DsarStepResult(true, false, rows, export.Notes.Count > 0 ? string.Join(" ", export.Notes) : null);
        }

        /// <summary>Returns a failed result, or null when the export is filled in.</summary>
        private async Task<DsarStepResult?> ExportExternalSourceAsync(
            ComplianceJob job,
            DataSourceConfig dataSource,
            IReadOnlyList<SchemaFieldMapping> mappings,
            DsarSourceExport export,
            CancellationToken cancellationToken)
        {
            if (dataSource.ConnectionMode != ConnectorModes.DirectTls)
                return new DsarStepResult(false, true, 0, $"DSAR export in connection mode '{dataSource.ConnectionMode}' is not available yet.");

            var keys = await _identityMaps.GetExternalKeysAsync(
                job.OrganizationId, job.DataPrincipalId!.Value, dataSource.Id, cancellationToken);
            if (keys.Count == 0)
            {
                export.Notes.Add("No identity link for this person in this source, so no rows were read. Link the key (Identity linking) and run a new export if the person has records here.");
                return null;
            }

            ResolvedSourceConnection connection;
            try
            {
                connection = await _connectionResolver.ResolveDiscoveryAsync(dataSource, "DSAR export", cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return new DsarStepResult(false, true, 0, ex.Message);
            }

            var groups = mappings
                .Where(m => !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
                .GroupBy(m => $"{m.SchemaName}.{m.TableName}|{m.LookupKeyColumn}".ToLowerInvariant())
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                var first = group.First();
                var mapped = group
                    .GroupBy(m => m.ColumnName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                // The key column first, so the person can see which record the rows belong to.
                var columns = new List<string> { first.LookupKeyColumn };
                columns.AddRange(mapped.Select(m => m.ColumnName)
                    .Where(c => !string.Equals(c, first.LookupKeyColumn, StringComparison.OrdinalIgnoreCase)));

                List<Dictionary<string, string?>> rows;
                try
                {
                    rows = await connection.Connector.ReadRowsByKeyAsync(
                        connection.ConnectionString, first.SchemaName, first.TableName, first.LookupKeyColumn,
                        columns, keys, _maxRowsPerTable + 1, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "DSAR export could not read {Schema}.{Table} of data source {DataSourceId}.",
                        first.SchemaName, first.TableName, dataSource.Id);
                    return new DsarStepResult(false, false, 0,
                        $"Could not read {first.SchemaName}.{first.TableName}: {connection.Connector.DescribeFailure(ex)}");
                }

                var table = new DsarTableExport
                {
                    Title = $"{first.SchemaName}.{first.TableName}",
                    LookupKeyColumn = first.LookupKeyColumn,
                    Columns = columns.Select(c =>
                    {
                        var m = mapped.FirstOrDefault(x => string.Equals(x.ColumnName, c, StringComparison.OrdinalIgnoreCase));
                        return new DsarColumnInfo(c, m?.CanonicalField?.ToString(), m?.Classification?.ToString());
                    }).ToList(),
                    Truncated = rows.Count > _maxRowsPerTable,
                    Rows = rows.Take(_maxRowsPerTable).ToList()
                };

                if (table.Truncated)
                    export.Notes.Add($"{table.Title}: more than {_maxRowsPerTable} rows; only the first {_maxRowsPerTable} are included.");

                export.Tables.Add(table);
            }

            return null;
        }

        /// <summary>The person's own records in Kavach: profile, identifiers, consents and privacy requests.</summary>
        private async Task<bool> ExportKavachRecordsAsync(
            Guid organizationId, Guid dataPrincipalId, DsarSourceExport export, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var p = await _principals.Get360ViewEntityAsync(dataPrincipalId, organizationId);
            if (p == null) return false;

            static string? D(DateTime? d) => d?.ToString("O");

            export.Tables.Add(Section("Kavach profile",
                new[] { "ReferenceId", "FullName", "DisplayName", "Email", "Mobile", "ConsumerNo", "DateOfBirth", "Class", "PreferredLocale", "RequiresGuardianConsent", "IsActive", "CreatedAt", "UpdatedAt" },
                new[]
                {
                    new Dictionary<string, string?>
                    {
                        ["ReferenceId"] = p.ReferenceId, ["FullName"] = p.FullName, ["DisplayName"] = p.DisplayName,
                        ["Email"] = p.Email, ["Mobile"] = p.Mobile, ["ConsumerNo"] = p.ConsumerNo,
                        ["DateOfBirth"] = D(p.DateOfBirth), ["Class"] = p.Class, ["PreferredLocale"] = p.PreferredLocale,
                        ["RequiresGuardianConsent"] = p.RequiresGuardianConsent.ToString(), ["IsActive"] = p.IsActive.ToString(),
                        ["CreatedAt"] = D(p.CreatedAt), ["UpdatedAt"] = D(p.UpdatedAt)
                    }
                }));

            export.Tables.Add(Section("Kavach identifiers",
                new[] { "Kind", "Value", "IsPrimary", "IsVerified" },
                p.Identifiers.OrderBy(i => i.Kind).Select(i => new Dictionary<string, string?>
                {
                    ["Kind"] = i.Kind, ["Value"] = i.Value, ["IsPrimary"] = i.IsPrimary.ToString(), ["IsVerified"] = i.IsVerified.ToString()
                })));

            export.Tables.Add(Section("Kavach consents",
                new[] { "ReceiptId", "ReferenceNumber", "Version", "Channel", "OverallStatus", "GivenAt", "Purpose", "PurposeCode", "Decision", "Status", "ExpiryDate" },
                p.ConsentRecords.OrderBy(c => c.CreatedAt).SelectMany(c => c.ConsentDetails.Select(d => new Dictionary<string, string?>
                {
                    ["ReceiptId"] = c.ReceiptId, ["ReferenceNumber"] = c.ReferenceNumber, ["Version"] = c.Version.ToString(),
                    ["Channel"] = c.Channel.ToString(), ["OverallStatus"] = c.OverallStatus.ToString(), ["GivenAt"] = D(c.CreatedAt),
                    ["Purpose"] = d.ConsentPurpose?.ShortName, ["PurposeCode"] = d.ConsentPurpose?.Code,
                    ["Decision"] = d.Decision, ["Status"] = d.Status, ["ExpiryDate"] = D(d.ExpiryDate)
                }))));

            export.Tables.Add(Section("Kavach privacy requests",
                new[] { "ReferenceId", "RequestType", "Status", "CreatedAt", "ResolvedAt" },
                p.PrivacyRequests.OrderBy(r => r.CreatedAt).Select(r => new Dictionary<string, string?>
                {
                    ["ReferenceId"] = r.ReferenceId, ["RequestType"] = r.RequestType.ToString(), ["Status"] = r.Status.ToString(),
                    ["CreatedAt"] = D(r.CreatedAt), ["ResolvedAt"] = D(r.ResolvedAt)
                })));

            return true;
        }

        private static DsarTableExport Section(string title, string[] columns, IEnumerable<Dictionary<string, string?>> rows) => new()
        {
            Title = title,
            Columns = columns.Select(c => new DsarColumnInfo(c, null, null)).ToList(),
            Rows = rows.ToList()
        };

        // ------------------------------------------------------------------ download

        public async Task<DsarExportFile> BuildDownloadAsync(Guid organizationId, Guid jobId, CancellationToken cancellationToken = default)
        {
            var job = await _jobRepository.GetByIdAsync(jobId, organizationId, cancellationToken)
                      ?? throw new KeyNotFoundException("Compliance job not found.");

            if (job.JobType != ComplianceJobType.DsarExport)
                throw new InvalidOperationException("This job is not a DSAR export.");
            if (job.Status is not (ComplianceJobStatus.Completed or ComplianceJobStatus.PartiallyCompleted))
                throw new InvalidOperationException($"The export is not ready yet (job status: {job.Status}).");

            var exports = await _store.LoadJobAsync(organizationId, jobId, cancellationToken);
            if (exports.Count == 0)
                throw new InvalidOperationException($"The export has expired (kept {_retentionDays} days) or nothing was exported. Run a new DSAR export.");

            var savedAt = _store.GetSavedAtUtc(organizationId, jobId) ?? DateTime.UtcNow;
            var missing = job.Steps
                .Where(s => s.Status != ComplianceStepStatus.Completed)
                .Select(s => $"{s.DataSource?.SourceName ?? s.DataSourceId.ToString()}: {s.Status} - {s.ErrorSanitized}")
                .ToList();

            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                AddEntry(zip, "README.txt", Encoding.UTF8.GetBytes(BuildReadme(job, exports, missing, savedAt)));

                var data = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    jobId = job.Id,
                    dataPrincipalId = job.DataPrincipalId,
                    generatedAtUtc = savedAt,
                    sources = exports,
                    notIncluded = missing
                }, new JsonSerializerOptions { WriteIndented = true });
                AddEntry(zip, "data.json", data);

                var index = 1;
                foreach (var export in exports.Where(e => e.Tables.Count > 0))
                {
                    var folder = $"{index++:00}_{SafeName(export.SourceName)}";
                    foreach (var table in export.Tables)
                        AddEntry(zip, $"{folder}/{SafeName(table.Title)}.csv", BuildCsv(table));
                }
            }

            // No name or key in the file name: it is personal data.
            return new DsarExportFile($"DSAR_{job.Id:N}_{savedAt:yyyyMMdd}.zip", buffer.ToArray());
        }

        public int DeleteExpired() => _store.DeleteOlderThan(DateTime.UtcNow.AddDays(-_retentionDays));

        private string BuildReadme(ComplianceJob job, List<DsarSourceExport> exports, List<string> missing, DateTime savedAt)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kavach - Data Principal access export (DPDP right to access)");
            sb.AppendLine("============================================================");
            sb.AppendLine($"Job:            {job.Id}");
            sb.AppendLine($"Data principal: {job.DataPrincipalId}");
            sb.AppendLine($"Exported (UTC): {savedAt:yyyy-MM-dd HH:mm}");
            sb.AppendLine($"Available until: {savedAt.AddDays(_retentionDays):yyyy-MM-dd} (then deleted from Kavach)");
            sb.AppendLine();
            sb.AppendLine("Only the columns approved by the DPO as personal data are included, and only rows linked to this person.");
            sb.AppendLine("data.json has everything; each folder has one CSV per table.");
            sb.AppendLine();
            sb.AppendLine("Sources:");
            foreach (var e in exports)
            {
                var version = e.MappingVersion.HasValue ? $", mapping v{e.MappingVersion}" : string.Empty;
                sb.AppendLine($"- {e.SourceName} ({e.DbType}{version}): {e.Tables.Sum(t => t.Rows.Count)} row(s) in {e.Tables.Count} table(s)");
                foreach (var note in e.Notes) sb.AppendLine($"    note: {note}");
            }

            if (missing.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("NOT included (these sources did not finish):");
                foreach (var m in missing) sb.AppendLine($"- {m}");
            }

            sb.AppendLine();
            sb.AppendLine("This file contains personal data. Share it only with the verified data principal, over a secure channel.");
            return sb.ToString();
        }

        private static byte[] BuildCsv(DsarTableExport table)
        {
            var sb = new StringBuilder();
            var names = table.Columns.Select(c => c.Name).ToList();
            sb.AppendLine(CsvUtil.Row(names));
            foreach (var row in table.Rows)
                sb.AppendLine(CsvUtil.Row(names.Select(n => row.TryGetValue(n, out var v) ? v : null)));
            return CsvUtil.ToBytes(sb);
        }

        private static void AddEntry(ZipArchive zip, string name, byte[] content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(content, 0, content.Length);
        }

        private static string SafeName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':' }).ToHashSet();
            var cleaned = new string(value.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim();
            if (cleaned.Length > 60) cleaned = cleaned[..60];
            return string.IsNullOrWhiteSpace(cleaned) ? "source" : cleaned;
        }
    }
}
