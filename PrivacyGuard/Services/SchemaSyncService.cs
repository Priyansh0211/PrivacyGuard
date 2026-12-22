using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 5: keeps a data source's table inventory and column suggestions fresh and tells people when the
    /// live schema no longer matches the DPO-approved mapping version. Never changes a mapping or a version
    /// (the approved snapshot stays frozen); it only records findings. Reads metadata only, never row values.
    /// </summary>
    public class SchemaSyncService : ISchemaSyncService
    {
        public const int MinIntervalHours = 1;
        public const int MaxIntervalHours = 168; // one week

        private const int FallbackIntervalHours = 24;
        private const int MaxErrorLength = 500;
        private const int MinAcknowledgeNoteLength = 5;
        private const int MaxAcknowledgeNoteLength = 300;
        private const int MaxFindingDetailLength = 400;

        /// <summary>A crashed server frees the source again after this long.</summary>
        private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(30);

        /// <summary>First retry after a failed sync; doubles each time, never longer than the source's interval.</summary>
        private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(15);

        private readonly ISchemaSyncRepository _sync;
        private readonly IDataSourceRepository _dataSources;
        private readonly ITableScopeRepository _tableScopes;
        private readonly IColumnSuggestionRepository _suggestionRows;
        private readonly IMappingVersionRepository _versions;
        private readonly ITableInventoryService _inventory;
        private readonly IColumnSuggestionService _suggestions;
        private readonly ISourceConnectionResolver _connectionResolver;
        private readonly ISourceConnectorFactory _connectors;
        private readonly int _defaultIntervalHours;
        private readonly int _runRetentionDays;
        private readonly ILogger<SchemaSyncService> _logger;

        public SchemaSyncService(
            ISchemaSyncRepository sync,
            IDataSourceRepository dataSources,
            ITableScopeRepository tableScopes,
            IColumnSuggestionRepository suggestionRows,
            IMappingVersionRepository versions,
            ITableInventoryService inventory,
            IColumnSuggestionService suggestions,
            ISourceConnectionResolver connectionResolver,
            ISourceConnectorFactory connectors,
            IConfiguration configuration,
            ILogger<SchemaSyncService> logger)
        {
            _sync = sync;
            _dataSources = dataSources;
            _tableScopes = tableScopes;
            _suggestionRows = suggestionRows;
            _versions = versions;
            _inventory = inventory;
            _suggestions = suggestions;
            _connectionResolver = connectionResolver;
            _connectors = connectors;
            _defaultIntervalHours = Math.Clamp(
                configuration.GetValue<int?>("SchemaSync:DefaultIntervalHours") ?? FallbackIntervalHours,
                MinIntervalHours, MaxIntervalHours);
            _runRetentionDays = Math.Max(7, configuration.GetValue<int?>("SchemaSync:RunRetentionDays") ?? 90);
            _logger = logger;
        }

        // ====================================================================================
        // Sync
        // ====================================================================================

        public async Task<SchemaSyncResult> SyncAsync(
            Guid organizationId,
            Guid dataSourceId,
            SyncTrigger trigger,
            Guid? userId,
            CancellationToken cancellationToken = default)
        {
            var ds = await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: false, cancellationToken)
                ?? throw new KeyNotFoundException("Data source not found.");

            if (ds.DbType == DataSourceDbType.Internal || !_connectors.Supports(ds.DbType))
                throw new InvalidOperationException($"Sync is not available for '{ds.DbType}' sources.");
            if (ds.ConnectionMode == ConnectorModes.ApiBridge)
                throw new InvalidOperationException("Schema sync needs a database login. An API Bridge source has none.");
            if (ds.ConnectionMode != ConnectorModes.DirectTls)
                throw new InvalidOperationException($"Connection mode '{ds.ConnectionMode}' is not available yet.");

            // One sync per source at a time, also across servers: whoever updates the lease row first wins.
            var owner = $"sync-{Guid.NewGuid():N}";
            var claimedAt = DateTime.UtcNow;
            var leaseUntil = claimedAt.Add(LeaseDuration);
            if (!await _sync.TryClaimLeaseAsync(ds.Id, owner, claimedAt, leaseUntil, cancellationToken))
                throw new SyncAlreadyRunningException();

            var totals = new SyncRunTotals();
            var runId = Guid.Empty;
            var outcome = SyncOutcome.Failed;
            string? error = null;

            try
            {
                // Whoever held the lease before us is gone, so a run still marked Running was cut short.
                await _sync.MarkInterruptedRunsAsync(ds.Id, claimedAt, cancellationToken);

                var run = new SyncRun
                {
                    OrganizationId = organizationId,
                    DataSourceId = ds.Id,
                    Trigger = trigger,
                    TriggeredByUserId = userId,
                    StartedAtUtc = claimedAt
                };
                runId = await _sync.StartRunAsync(run, cancellationToken);

                // 1. Table inventory (Step 2). Earlier scope decisions are kept by the scan itself.
                var scan = await _inventory.ScanAsync(organizationId, ds.Id, cancellationToken);
                totals.TablesFound = scan.TablesFound;
                totals.NewTables = scan.NewTables;
                totals.MissingTables = scan.MissingTables;
                totals.FlaggedForReReview = scan.FlaggedForReReview;

                // 2. Column suggestions (Step 3), names and types only: an unattended job never reads
                //    customer row values. Scores earlier worked out from sampled values stay as they were.
                var hasInScope = await _tableScopes.AnyInScopeAsync(organizationId, ds.Id, cancellationToken);
                if (hasInScope)
                {
                    var generated = await _suggestions.GenerateAsync(
                        organizationId, ds.Id, sampleValues: false, cancellationToken, keepSampledScores: true);
                    totals.SuggestionsRefreshed = true;
                    totals.NewSuggestions = generated.NewSuggestions;
                }

                // The two services above saved their own work; start the drift check from a clean tracker.
                _sync.ClearTracking();

                // 3. Drift against the approved mapping version (Step 4).
                await CheckDriftAsync(ds, totals, cancellationToken);

                outcome = SyncOutcome.Succeeded;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                outcome = SyncOutcome.Cancelled;
                error = "The sync was cancelled before it finished.";
                throw;
            }
            catch (Exception ex)
            {
                outcome = SyncOutcome.Failed;
                error = SafeMessage(ex);
                _logger.LogWarning(ex, "Sync failed for data source {DataSourceId}", ds.Id);
                throw;
            }
            finally
            {
                await FinishAsync(ds.Id, owner, runId, outcome, error, totals);
            }

            var saved = await _sync.GetRunAsync(runId, cancellationToken)
                ?? throw new InvalidOperationException("The sync run record was not found.");
            var status = await GetStatusAsync(organizationId, ds.Id, cancellationToken);
            return new SchemaSyncResult(MapRun(saved), status);
        }

        /// <summary>Writes the run's outcome and frees the source. Never throws: a failure here only delays the next sync until the lease expires.</summary>
        private async Task FinishAsync(Guid dataSourceId, string owner, Guid runId, SyncOutcome outcome, string? error, SyncRunTotals t)
        {
            var now = DateTime.UtcNow;
            var runStatus = outcome == SyncOutcome.Succeeded ? SyncRunStatus.Succeeded : SyncRunStatus.Failed;
            var statusText = outcome switch
            {
                SyncOutcome.Succeeded => "Succeeded",
                SyncOutcome.Cancelled => "Cancelled",
                _ => "Failed"
            };

            try
            {
                if (runId != Guid.Empty)
                    await _sync.CompleteRunAsync(runId, runStatus, now, t, error, CancellationToken.None);

                await _sync.ReleaseLeaseAsync(dataSourceId, owner, outcome, statusText, now, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not record the end of the sync for data source {DataSourceId}; the lease expires on its own.", dataSourceId);
            }
        }

        // ------------------------------------------------------------------ drift

        private async Task CheckDriftAsync(DataSourceConfig ds, SyncRunTotals totals, CancellationToken cancellationToken)
        {
            var organizationId = ds.OrganizationId;

            var version = await _versions.GetByStatusAsync(organizationId, ds.Id, MappingVersionStatus.Approved, cancellationToken);

            var found = new List<DriftCandidate>();

            if (version != null)
            {
                totals.MappingVersionNumber = version.VersionNumber;

                MappingSnapshot? snapshot = null;
                try
                {
                    snapshot = MappingSnapshotBuilder.Deserialize(version.SnapshotJson);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    snapshot = null;
                }

                if (snapshot == null
                    || !string.Equals(MappingSnapshotBuilder.ComputeHash(snapshot), version.SnapshotHash, StringComparison.Ordinal))
                {
                    // Same check as MappingVersionService.GetApprovedMappingsAsync: erasure refuses to run on this version.
                    found.Add(new DriftCandidate(
                        DriftKind.ApprovedVersionIntegrity, DriftSeverity.Blocking, string.Empty, string.Empty, null,
                        $"Approved mapping version v{version.VersionNumber} no longer matches its stored hash. Submit and approve the mappings again."));
                }
                else
                {
                    var resolved = await _connectionResolver.ResolveDiscoveryAsync(ds, "Sync", cancellationToken);
                    var connector = resolved.Connector;
                    var connStr = resolved.ConnectionString;

                    List<SourceColumn> columns;
                    try
                    {
                        columns = await connector.GetColumnsAsync(connStr, null, null, cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogWarning(ex, "Drift check could not read the columns of data source {DataSourceId}", ds.Id);
                        throw new InvalidOperationException("Unable to read the columns: " + connector.DescribeFailure(ex));
                    }

                    var approvedAt = version.DecidedAtUtc ?? version.SubmittedAtUtc;

                    var tables = await _tableScopes.GetDriftInfoAsync(organizationId, ds.Id, cancellationToken);

                    // Personal-looking columns that showed up after the approval and are still waiting for a person.
                    var openSuggestions = await _suggestionRows.GetOpenActionableCreatedAfterAsync(
                        organizationId, ds.Id, approvedAt, cancellationToken);

                    found = SchemaDriftDetector.Detect(snapshot, approvedAt, columns, tables, openSuggestions);
                }
            }

            await ReconcileFindingsAsync(ds, version, found, totals, cancellationToken);
        }

        /// <summary>
        /// Brings the stored findings in line with this run: new differences are added, known ones refreshed,
        /// reappearing ones reopened, and findings that are no longer seen (fixed, or another version is now
        /// approved) are closed. Only called after the schema was read successfully, so a failed run never closes anything.
        /// </summary>
        private async Task ReconcileFindingsAsync(
            DataSourceConfig ds, MappingVersion? version, List<DriftCandidate> found, SyncRunTotals totals, CancellationToken cancellationToken)
        {
            var versionId = version?.Id ?? Guid.Empty;
            var versionNumber = version?.VersionNumber ?? 0;
            var now = DateTime.UtcNow;

            var detected = new Dictionary<string, DriftCandidate>(StringComparer.Ordinal);
            foreach (var c in found)
                detected.TryAdd(c.Fingerprint(versionId), c);

            var fingerprints = detected.Keys.ToList();
            var existing = await _sync.GetFindingsForReconcileAsync(ds.OrganizationId, ds.Id, fingerprints, cancellationToken);
            var existingByFingerprint = existing.ToDictionary(f => f.Fingerprint, StringComparer.Ordinal);

            var active = new List<SchemaDriftFinding>();
            int added = 0, resolved = 0;

            foreach (var (fingerprint, candidate) in detected)
            {
                var detail = candidate.Detail.Length <= MaxFindingDetailLength
                    ? candidate.Detail
                    : candidate.Detail[..MaxFindingDetailLength];

                if (!existingByFingerprint.TryGetValue(fingerprint, out var row))
                {
                    row = new SchemaDriftFinding
                    {
                        OrganizationId = ds.OrganizationId,
                        DataSourceId = ds.Id,
                        MappingVersionId = versionId,
                        MappingVersionNumber = versionNumber,
                        Kind = candidate.Kind,
                        SchemaName = candidate.SchemaName,
                        TableName = candidate.TableName,
                        ColumnName = candidate.ColumnName,
                        Fingerprint = fingerprint,
                        FirstDetectedAtUtc = now
                    };
                    _sync.AddFinding(row);
                    added++;
                }
                else if (row.Status == DriftFindingStatus.Resolved)
                {
                    // The same difference came back after it had been closed.
                    row.Status = DriftFindingStatus.Open;
                    row.ResolvedAtUtc = null;
                    row.AcknowledgedByUserId = null;
                    row.AcknowledgedAtUtc = null;
                    row.AcknowledgeNote = null;
                    row.FirstDetectedAtUtc = now;
                    added++;
                }

                row.Severity = candidate.Severity;
                row.Detail = detail;
                row.LastSeenAtUtc = now;
                active.Add(row);
            }

            foreach (var row in existing)
            {
                if (row.Status == DriftFindingStatus.Resolved || detected.ContainsKey(row.Fingerprint)) continue;
                row.Status = DriftFindingStatus.Resolved;
                row.ResolvedAtUtc = now;
                resolved++;
            }

            try
            {
                await _sync.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Drift findings of data source {DataSourceId} changed at the same time", ds.Id);
                throw new InvalidOperationException("Drift findings were changed at the same time. The next sync will try again.");
            }

            totals.NewFindings = added;
            totals.ResolvedFindings = resolved;
            totals.OpenBlocking = active.Count(f => f.Severity == DriftSeverity.Blocking);
            totals.OpenWarnings = active.Count(f => f.Severity == DriftSeverity.Warning && f.Status == DriftFindingStatus.Open);
        }

        // ====================================================================================
        // Scheduling
        // ====================================================================================

        public async Task<List<DueSyncSource>> GetDueSourcesAsync(
            DateTime nowUtc, int max, CancellationToken cancellationToken = default)
        {
            // A source is only synced on a schedule after a person has scanned it once and reviewed its tables.
            var rows = await _sync.GetSyncCandidatesAsync(nowUtc, cancellationToken);

            return rows
                .Where(r => _connectors.Supports(r.DbType))
                .Select(r => new
                {
                    r.Id,
                    r.OrganizationId,
                    Due = ComputeNextDue(false, EffectiveInterval(r.SyncIntervalHours), r.LastSyncAttemptAtUtc,
                        r.LastInventoryScanAtUtc, r.ConsecutiveSyncFailures)
                })
                .Where(r => r.Due.HasValue && r.Due.Value <= nowUtc)
                .OrderBy(r => r.Due)
                .Take(Math.Max(1, max))
                .Select(r => new DueSyncSource(r.OrganizationId, r.Id, r.Due!.Value))
                .ToList();
        }

        public async Task<int> PruneOldRunsAsync(CancellationToken cancellationToken = default)
        {
            var cutoff = DateTime.UtcNow.AddDays(-_runRetentionDays);
            return await _sync.DeleteRunsCompletedBeforeAsync(cutoff, cancellationToken);
        }

        private int EffectiveInterval(int? sourceInterval) =>
            Math.Clamp(sourceInterval ?? _defaultIntervalHours, MinIntervalHours, MaxIntervalHours);

        /// <summary>Last attempt or last manual scan (whichever is later) plus the interval; after failures, a shorter back-off.</summary>
        private static DateTime? ComputeNextDue(
            bool paused, int intervalHours, DateTime? lastAttemptAtUtc, DateTime? lastScanAtUtc, int consecutiveFailures)
        {
            if (paused) return null;

            DateTime? baseline = lastAttemptAtUtc;
            if (lastScanAtUtc.HasValue && (!baseline.HasValue || lastScanAtUtc.Value > baseline.Value))
                baseline = lastScanAtUtc;
            if (!baseline.HasValue) return null;

            var interval = TimeSpan.FromHours(intervalHours);
            var delay = interval;
            if (consecutiveFailures > 0)
            {
                var backoff = FirstRetryDelay * Math.Pow(2, Math.Min(consecutiveFailures - 1, 10));
                delay = backoff < interval ? backoff : interval;
            }
            return baseline.Value.Add(delay);
        }

        // ====================================================================================
        // Status, settings, history
        // ====================================================================================

        public async Task<SchemaSyncStatus> GetStatusAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            var ds = await LoadSourceAsync(organizationId, dataSourceId, cancellationToken);

            var lastRun = await _sync.GetLastRunAsync(organizationId, ds.Id, cancellationToken);
            var approved = await _versions.GetByStatusAsync(organizationId, ds.Id, MappingVersionStatus.Approved, cancellationToken);
            var approvedNumber = approved?.VersionNumber;
            var open = await _sync.GetUnresolvedFindingStatesAsync(organizationId, ds.Id, cancellationToken);

            var blocking = open.Count(f => f.Severity == DriftSeverity.Blocking);
            var warnings = open.Count(f => f.Severity == DriftSeverity.Warning && f.Status == DriftFindingStatus.Open);

            return new SchemaSyncStatus(
                ds.Id,
                BuildSettings(ds),
                lastRun == null ? null : MapRun(lastRun),
                approvedNumber,
                blocking,
                warnings,
                blocking > 0);
        }

        public async Task<SyncSettingsResponse> UpdateSettingsAsync(
            Guid organizationId, Guid dataSourceId, UpdateSyncSettingsRequest request, CancellationToken cancellationToken = default)
        {
            if (request.SyncIntervalHours is < MinIntervalHours or > MaxIntervalHours)
                throw new ArgumentException($"The interval must be between {MinIntervalHours} and {MaxIntervalHours} hours.");

            var ds = await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: true, cancellationToken)
                ?? throw new KeyNotFoundException("Data source not found.");

            if (ds.DbType == DataSourceDbType.Internal)
                throw new InvalidOperationException("The built-in data source has no schema to sync.");

            ds.SyncPaused = !request.SyncEnabled;
            ds.SyncIntervalHours = request.SyncIntervalHours;
            ds.UpdatedAtUtc = DateTime.UtcNow;
            await _sync.SaveChangesAsync(cancellationToken);

            return BuildSettings(ds);
        }

        public async Task<List<SyncRunResponse>> ListRunsAsync(
            Guid organizationId, Guid dataSourceId, int take, CancellationToken cancellationToken = default)
        {
            await LoadSourceAsync(organizationId, dataSourceId, cancellationToken);

            var rows = await _sync.ListRunsAsync(organizationId, dataSourceId, Math.Clamp(take, 1, 100), cancellationToken);

            return rows.Select(MapRun).ToList();
        }

        // ====================================================================================
        // Drift findings
        // ====================================================================================

        public async Task<DriftListResponse> GetDriftAsync(
            Guid organizationId, Guid dataSourceId, bool includeResolved, CancellationToken cancellationToken = default)
        {
            await LoadSourceAsync(organizationId, dataSourceId, cancellationToken);

            var rows = await _sync.GetFindingsAsync(organizationId, dataSourceId, includeResolved, cancellationToken);

            return new DriftListResponse(
                rows.Count(f => f.Severity == DriftSeverity.Blocking && f.Status != DriftFindingStatus.Resolved),
                rows.Count(f => f.Severity == DriftSeverity.Warning && f.Status == DriftFindingStatus.Open),
                rows.Select(MapFinding).ToList());
        }

        public async Task<DriftFindingResponse?> AcknowledgeAsync(
            Guid organizationId, Guid findingId, Guid? userId, string? note, CancellationToken cancellationToken = default)
        {
            var finding = await _sync.GetFindingForUpdateAsync(organizationId, findingId, cancellationToken);
            if (finding == null) return null;

            if (finding.Severity == DriftSeverity.Blocking)
                throw new InvalidOperationException(
                    "A blocking finding cannot be acknowledged. Fix the source, or submit and approve a new mapping version.");
            if (finding.Status == DriftFindingStatus.Resolved)
                throw new InvalidOperationException("This finding is already resolved.");

            var cleaned = note?.Trim() ?? string.Empty;
            if (cleaned.Length < MinAcknowledgeNoteLength)
                throw new ArgumentException("Add a short note saying why this is fine.");
            if (cleaned.Length > MaxAcknowledgeNoteLength)
                throw new ArgumentException($"The note can be at most {MaxAcknowledgeNoteLength} characters.");

            finding.Status = DriftFindingStatus.Acknowledged;
            finding.AcknowledgedByUserId = userId;
            finding.AcknowledgedAtUtc = DateTime.UtcNow;
            finding.AcknowledgeNote = cleaned;
            await _sync.SaveChangesAsync(cancellationToken);
            return MapFinding(finding);
        }

        public async Task<List<DriftFindingResponse>> GetBlockingFindingsAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            var rows = await _sync.GetBlockingFindingsAsync(organizationId, dataSourceId, cancellationToken);
            return rows.Select(MapFinding).ToList();
        }

        // ====================================================================================
        // Helpers
        // ====================================================================================

        private async Task<DataSourceConfig> LoadSourceAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken) =>
            await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: false, cancellationToken)
            ?? throw new KeyNotFoundException("Data source not found.");

        /// <summary>
        /// What is stored on the run and shown to people. The scan and suggestion services already turn driver
        /// errors into safe text; anything unexpected is replaced, as its message could name hosts, users or SQL.
        /// </summary>
        private static string SafeMessage(Exception ex)
        {
            var text = ex switch
            {
                InvalidOperationException or KeyNotFoundException or ArgumentException => ex.Message,
                OperationCanceledException => "The sync was cancelled before it finished.",
                _ => "Unexpected error. See the server log."
            };
            return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
        }

        private SyncSettingsResponse BuildSettings(DataSourceConfig ds)
        {
            var interval = EffectiveInterval(ds.SyncIntervalHours);
            return new SyncSettingsResponse(
                !ds.SyncPaused,
                interval,
                ds.SyncIntervalHours == null,
                ds.LastSyncAttemptAtUtc,
                ds.LastSyncStatus ?? "Never",
                ds.ConsecutiveSyncFailures,
                ComputeNextDue(ds.SyncPaused, interval, ds.LastSyncAttemptAtUtc, ds.LastInventoryScanAtUtc, ds.ConsecutiveSyncFailures));
        }

        private static SyncRunResponse MapRun(SyncRun r) => new(
            r.Id, r.DataSourceId, r.Trigger, r.TriggeredByUserId, r.Status, r.StartedAtUtc, r.CompletedAtUtc,
            r.TablesFound, r.NewTables, r.MissingTables, r.FlaggedForReReview,
            r.SuggestionsRefreshed, r.NewSuggestions,
            r.MappingVersionNumber, r.NewFindings, r.ResolvedFindings, r.OpenBlocking, r.OpenWarnings,
            r.ErrorMessage);

        private static DriftFindingResponse MapFinding(SchemaDriftFinding f) => new(
            f.Id, f.DataSourceId, f.MappingVersionId, f.MappingVersionNumber,
            f.Kind, f.Severity, f.SchemaName, f.TableName, f.ColumnName, f.Detail,
            f.Status,
            f.Severity == DriftSeverity.Blocking && f.Status != DriftFindingStatus.Resolved,
            f.FirstDetectedAtUtc, f.LastSeenAtUtc, f.ResolvedAtUtc,
            f.AcknowledgedByUserId, f.AcknowledgedAtUtc, f.AcknowledgeNote);
    }
}
