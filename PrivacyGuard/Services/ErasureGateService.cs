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
    /// Step 6: stops an erasure when the source's schema no longer matches the approved mapping version.
    /// Without this, a renamed lookup key or a dropped column makes the erasure fail half-way, or (worse)
    /// finish while personal data in a moved column is left behind.
    /// </summary>
    public class ErasureGateService : IErasureGateService
    {
        private const int MaxIssuesInMessage = 3;
        private const int MaxMessageLength = 1000;

        private readonly ISchemaSyncRepository _sync;
        private readonly IDataSourceRepository _dataSources;
        private readonly IMappingVersionService _mappingVersions;
        private readonly ISourceConnectionResolver _connectionResolver;
        private readonly ILogger<ErasureGateService> _logger;
        private readonly bool _enforce;
        private readonly bool _liveCheck;
        private readonly bool _requireLiveCheck;

        public ErasureGateService(
            ISchemaSyncRepository sync,
            IDataSourceRepository dataSources,
            IMappingVersionService mappingVersions,
            ISourceConnectionResolver connectionResolver,
            IConfiguration configuration,
            ILogger<ErasureGateService> logger)
        {
            _sync = sync;
            _dataSources = dataSources;
            _mappingVersions = mappingVersions;
            _connectionResolver = connectionResolver;
            _logger = logger;
            _enforce = configuration.GetValue<bool?>("ErasureGate:Enforce") ?? true;
            _liveCheck = configuration.GetValue<bool?>("ErasureGate:LiveSchemaCheck") ?? true;
            _requireLiveCheck = configuration.GetValue<bool?>("ErasureGate:RequireLiveCheck") ?? false;
        }

        public async Task<ErasureGateResult> CheckAsync(
            Guid organizationId,
            DataSourceConfig dataSource,
            ApprovedMappingSet approved,
            CancellationToken cancellationToken = default)
        {
            var issues = new List<ErasureGateIssue>();
            var notes = new List<string>();

            // 1. What the last schema sync found for this exact approved version.
            //    Findings of older versions do not matter: the job is pinned to this version.
            var findings = await _sync.GetBlockingFindingsAsync(organizationId, dataSource.Id, cancellationToken);
            foreach (var f in findings.Where(f => f.MappingVersionId == approved.VersionId))
            {
                issues.Add(new ErasureGateIssue(
                    ErasureGateIssueSource.SyncFinding, f.Kind, f.SchemaName, f.TableName, f.ColumnName, f.Detail));
            }

            // 2. The live schema, read just now. Catches changes made after the last sync.
            var erasable = approved.Mappings.Where(m => !m.IsExemptFromErasure).ToList();
            var liveCheckRan = false;

            if (!_liveCheck)
            {
                notes.Add("Live schema check is switched off (ErasureGate:LiveSchemaCheck).");
            }
            else if (erasable.Count > 0)
            {
                var problem = await RunLiveCheckAsync(dataSource, erasable, issues, cancellationToken);
                if (problem == null)
                {
                    liveCheckRan = true;
                }
                else if (_requireLiveCheck)
                {
                    issues.Add(new ErasureGateIssue(
                        ErasureGateIssueSource.LiveCheck, null, string.Empty, string.Empty, null,
                        "The live schema check could not run: " + problem));
                }
                else
                {
                    notes.Add("Live schema check skipped: " + problem);
                }
            }

            if (issues.Count > 0 && !_enforce)
                notes.Add("ErasureGate:Enforce is off, so these issues are reported but do not block erasure.");

            var blocked = _enforce && issues.Count > 0;
            return new ErasureGateResult(
                !blocked,
                blocked ? BuildBlockedReason(issues) : null,
                approved.VersionNumber,
                issues,
                notes,
                liveCheckRan,
                DateTime.UtcNow);
        }

        public async Task<ErasureReadinessResponse> GetReadinessAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            var ds = await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: false, cancellationToken)
                     ?? throw new KeyNotFoundException("Data source not found.");

            var now = DateTime.UtcNow;
            var none = new List<ErasureGateIssue>();

            if (!_mappingVersions.IsApprovalRequired(ds.DbType))
            {
                return new ErasureReadinessResponse(
                    ds.Id, ds.SourceName, false, true, null, null, none,
                    new List<string> { "This source runs on its live mappings; no approved version or schema check is needed." },
                    false, now);
            }

            ApprovedMappingSet? approved;
            try
            {
                approved = await _mappingVersions.GetApprovedMappingsAsync(organizationId, ds.Id, cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                // Integrity check of the approved snapshot failed: the message is safe to show.
                return new ErasureReadinessResponse(
                    ds.Id, ds.SourceName, true, false, null, "Blocked: " + ex.Message, none, new List<string>(), false, now);
            }

            if (approved == null)
            {
                return new ErasureReadinessResponse(
                    ds.Id, ds.SourceName, true, false, null,
                    "Blocked: this data source has no DPO-approved mapping version. Submit the mappings for approval first.",
                    none, new List<string>(), false, now);
            }

            var gate = await CheckAsync(organizationId, ds, approved, cancellationToken);
            return new ErasureReadinessResponse(
                ds.Id, ds.SourceName, true, gate.Allowed, gate.ApprovedVersionNumber, gate.BlockedReason,
                gate.Issues, gate.Notes, gate.LiveCheckRan, gate.CheckedAtUtc);
        }

        /// <summary>Returns null when the check ran, or a safe message saying why it could not run.</summary>
        private async Task<string?> RunLiveCheckAsync(
            DataSourceConfig dataSource,
            List<SchemaFieldMapping> erasable,
            List<ErasureGateIssue> issues,
            CancellationToken cancellationToken)
        {
            ResolvedSourceConnection resolved;
            try
            {
                resolved = await _connectionResolver.ResolveDiscoveryAsync(dataSource, "The erasure schema check", cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }

            List<SourceColumn> columns;
            try
            {
                columns = await resolved.Connector.GetColumnsAsync(resolved.ConnectionString, null, null, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Erasure schema check could not read the columns of data source {DataSourceId}.", dataSource.Id);
                return resolved.Connector.DescribeFailure(ex);
            }

            // Already reported by the sync? Then do not list it twice.
            var known = issues
                .Select(i => IssueKey(i.Kind, i.SchemaName, i.TableName, i.ColumnName))
                .ToHashSet();

            foreach (var c in SchemaDriftDetector.DetectErasureBlockers(erasable, columns))
            {
                if (!known.Add(IssueKey(c.Kind, c.SchemaName, c.TableName, c.ColumnName))) continue;
                issues.Add(new ErasureGateIssue(
                    ErasureGateIssueSource.LiveCheck, c.Kind, c.SchemaName, c.TableName, c.ColumnName, c.Detail));
            }

            return null;
        }

        private static string IssueKey(DriftKind? kind, string schema, string table, string? column) =>
            $"{(int?)kind}|{schema}|{table}|{column}".ToLowerInvariant();

        private static string BuildBlockedReason(List<ErasureGateIssue> issues)
        {
            var listed = string.Join(" ", issues.Take(MaxIssuesInMessage).Select(i => i.Detail));
            var more = issues.Count > MaxIssuesInMessage ? $" (+{issues.Count - MaxIssuesInMessage} more)" : string.Empty;
            var text = "Blocked: the source schema no longer matches the approved mapping version. "
                       + listed + more
                       + " Fix the source, or update the mappings and approve a new version, then create a new dry run.";
            return text.Length <= MaxMessageLength ? text : text[..(MaxMessageLength - 3)] + "...";
        }
    }
}
