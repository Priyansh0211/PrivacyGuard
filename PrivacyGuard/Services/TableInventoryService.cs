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
    public class TableInventoryService : ITableInventoryService
    {
        /// <summary>Above this, ask the DBA to limit the login to the schemas that matter.</summary>
        private const int MaxTablesPerScan = 5000;

        private const int MinExclusionReasonLength = 5;
        private const int MaxExclusionReasonLength = 500;

        private const string AutoExclusionReason =
            "Accepted Kavach suggestion: no personal columns or links to people found.";

        private readonly ITableScopeRepository _tableScopes;
        private readonly IDataSourceRepository _dataSources;
        private readonly ISourceConnectionResolver _connectionResolver;
        private readonly ILogger<TableInventoryService> _logger;

        public TableInventoryService(
            ITableScopeRepository tableScopes,
            IDataSourceRepository dataSources,
            ISourceConnectionResolver connectionResolver,
            ILogger<TableInventoryService> logger)
        {
            _tableScopes = tableScopes;
            _dataSources = dataSources;
            _connectionResolver = connectionResolver;
            _logger = logger;
        }

        public async Task<InventoryScanResult> ScanAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            var ds = await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: true, cancellationToken)
                ?? throw new KeyNotFoundException("Data source not found.");

            if (ds.DbType == DataSourceDbType.Internal)
                throw new InvalidOperationException("The internal Kavach source has no tables to scan.");

            var resolved = await _connectionResolver.ResolveDiscoveryAsync(ds, "Table inventory", cancellationToken);
            var connector = resolved.Connector;
            var connStr = resolved.ConnectionString;

            List<SourceTable> tables;
            List<SourceColumn> columns;
            List<SourceForeignKey> foreignKeys;
            // Driver exceptions (some are InvalidOperationException too) never reach the caller as-is:
            // their text can name hosts, users or SQL.
            try
            {
                tables = await connector.GetTablesAsync(connStr, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Inventory scan failed (tables) for data source {DataSourceId}", ds.Id);
                throw new InvalidOperationException("Unable to read the table list: " + connector.DescribeFailure(ex));
            }

            if (tables.Count > MaxTablesPerScan)
            {
                throw new InvalidOperationException(
                    $"This database has {tables.Count} tables, more than the {MaxTablesPerScan} Kavach scans at once. " +
                    "Ask the DBA to limit the read-only login to the schemas that hold personal data.");
            }

            try
            {
                columns = await connector.GetColumnsAsync(connStr, null, null, cancellationToken);
                foreignKeys = await connector.GetForeignKeysAsync(connStr, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Inventory scan failed (columns/keys) for data source {DataSourceId}", ds.Id);
                throw new InvalidOperationException("Unable to read the table list: " + connector.DescribeFailure(ex));
            }

            var classified = TableClassifier.Classify(tables, columns, foreignKeys);
            var columnCounts = columns
                .GroupBy(c => TableClassifier.Key(c.SchemaName, c.TableName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var existing = await _tableScopes.GetByDataSourceAsync(organizationId, ds.Id, cancellationToken);
            var existingByKey = existing.ToDictionary(
                t => TableClassifier.Key(t.SchemaName, t.TableName), StringComparer.OrdinalIgnoreCase);

            var now = DateTime.UtcNow;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int newTables = 0, flagged = 0;

            foreach (var table in tables)
            {
                var key = TableClassifier.Key(table.SchemaName, table.TableName);
                if (!seen.Add(key)) continue;

                if (table.SchemaName.Length > 128 || table.TableName.Length > 128)
                {
                    _logger.LogInformation("Skipping table with a name longer than 128 characters in data source {DataSourceId}", ds.Id);
                    continue;
                }

                var c = classified[key];
                var objectType = string.Equals(table.ObjectType, "View", StringComparison.OrdinalIgnoreCase) ? "View" : "Table";

                if (!existingByKey.TryGetValue(key, out var row))
                {
                    row = new TableScope
                    {
                        OrganizationId = organizationId,
                        DataSourceId = ds.Id,
                        SchemaName = table.SchemaName,
                        TableName = table.TableName,
                        FirstSeenAtUtc = now,
                        CreatedAtUtc = now
                    };
                    _tableScopes.Add(row);
                    newTables++;
                }
                else
                {
                    // A decided table whose suggestion changed must be looked at again (e.g. an
                    // out-of-scope table that now has an email column). The decision itself stays.
                    if (row.Decision != ScopeDecision.Pending && row.SuggestedCategory != c.Category && !row.NeedsReReview)
                    {
                        row.NeedsReReview = true;
                        flagged++;
                    }
                    row.UpdatedAtUtc = now;
                }

                row.ObjectType = objectType;
                row.ApproxRowCount = table.ApproxRowCount;
                row.ColumnCount = columnCounts.TryGetValue(key, out var n) ? n : 0;
                row.SuggestedCategory = c.Category;
                row.Sensitivity = c.Sensitivity;
                row.IsPossibleBackup = c.IsPossibleBackup;
                row.ReasonsJson = JsonSerializer.Serialize(c.Reasons);
                row.PersonalColumnsJson = JsonSerializer.Serialize(c.PersonalColumns);
                row.LastScannedAtUtc = now;
                row.IsMissingInLatestScan = false;
            }

            var missing = 0;
            foreach (var row in existing)
            {
                if (seen.Contains(TableClassifier.Key(row.SchemaName, row.TableName))) continue;
                if (!row.IsMissingInLatestScan)
                {
                    row.IsMissingInLatestScan = true;
                    row.UpdatedAtUtc = now;
                }
                missing++;
            }

            ds.LastInventoryScanAtUtc = now;
            ds.UpdatedAtUtc = now;

            try
            {
                // Saves the TableScope rows and the data source's scan time together (same DbContext).
                await _tableScopes.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                // Two scans of the same source at once: the unique index stops duplicate rows.
                _logger.LogWarning(ex, "Concurrent inventory scan for data source {DataSourceId}", ds.Id);
                throw new InvalidOperationException("Another scan of this data source is running. Try again in a minute.");
            }

            var summary = await BuildSummaryAsync(organizationId, ds.Id, cancellationToken);
            return new InventoryScanResult(ds.Id, seen.Count, newTables, missing, flagged, summary, now);
        }

        public async Task<TableInventoryListResponse> GetAsync(
            Guid organizationId,
            TableInventoryQuery query,
            CancellationToken cancellationToken = default)
        {
            // The summary counts the whole source (or all sources); the filters only narrow the list.
            var summary = Summarize(await _tableScopes.GetSummaryRowsAsync(
                organizationId, query.DataSourceId, query.IncludeMissing, cancellationToken));

            var rows = await _tableScopes.SearchAsync(organizationId, query, cancellationToken);

            return new TableInventoryListResponse(summary, rows.Select(MapToResponse).ToList());
        }

        public async Task<TableScopeResponse?> DecideAsync(
            Guid organizationId,
            Guid tableScopeId,
            Guid? userId,
            TableScopeDecisionRequest request,
            CancellationToken cancellationToken = default)
        {
            if (!Enum.IsDefined(request.Decision))
                throw new ArgumentException("Unknown decision.");

            var row = await _tableScopes.GetActiveByIdAsync(organizationId, tableScopeId, cancellationToken);
            if (row == null)
                return null;

            var now = DateTime.UtcNow;
            switch (request.Decision)
            {
                case ScopeDecision.OutOfScope:
                    var reason = request.ExclusionReason?.Trim() ?? string.Empty;
                    if (reason.Length < MinExclusionReasonLength)
                        throw new ArgumentException("Give a reason for leaving this table out of scope.");
                    if (reason.Length > MaxExclusionReasonLength)
                        throw new ArgumentException($"The reason can be at most {MaxExclusionReasonLength} characters.");
                    row.ExclusionReason = reason;
                    row.DecidedByUserId = userId;
                    row.DecidedAtUtc = now;
                    break;

                case ScopeDecision.InScope:
                    row.ExclusionReason = null;
                    row.DecidedByUserId = userId;
                    row.DecidedAtUtc = now;
                    break;

                default: // Pending: undo the decision
                    row.ExclusionReason = null;
                    row.DecidedByUserId = null;
                    row.DecidedAtUtc = null;
                    break;
            }

            row.Decision = request.Decision;
            row.NeedsReReview = false;
            row.UpdatedAtUtc = now;

            await _tableScopes.SaveChangesAsync(cancellationToken);
            return MapToResponse(row);
        }

        public async Task<AcceptSuggestionsResult> AcceptSuggestionsAsync(
            Guid organizationId,
            Guid dataSourceId,
            Guid? userId,
            CancellationToken cancellationToken = default)
        {
            var ds = await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: false, cancellationToken);
            if (ds == null)
                throw new KeyNotFoundException("Data source not found.");

            var pending = await _tableScopes.GetPendingAsync(organizationId, dataSourceId, cancellationToken);

            var now = DateTime.UtcNow;
            int inScope = 0, outOfScope = 0, left = 0;

            foreach (var row in pending)
            {
                if (row.SuggestedCategory is TableCategory.DirectPersonal or TableCategory.LinkedPersonal)
                {
                    row.Decision = ScopeDecision.InScope;
                    row.ExclusionReason = null;
                    inScope++;
                }
                // Backups and unreadable tables are never excluded automatically: a person decides.
                else if (row.SuggestedCategory == TableCategory.NonPersonal && !row.IsPossibleBackup)
                {
                    row.Decision = ScopeDecision.OutOfScope;
                    row.ExclusionReason = AutoExclusionReason;
                    outOfScope++;
                }
                else
                {
                    left++;
                    continue;
                }

                row.DecidedByUserId = userId;
                row.DecidedAtUtc = now;
                row.NeedsReReview = false;
                row.UpdatedAtUtc = now;
            }

            if (inScope + outOfScope > 0)
                await _tableScopes.SaveChangesAsync(cancellationToken);

            return new AcceptSuggestionsResult(inScope, outOfScope, left);
        }

        // ------------------------------------------------------------------------------------

        private async Task<TableInventorySummary> BuildSummaryAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken)
        {
            var summary = Summarize(await _tableScopes.GetSummaryRowsAsync(
                organizationId, dataSourceId, includeMissing: false, cancellationToken));
            var missing = await _tableScopes.CountMissingAsync(organizationId, dataSourceId, cancellationToken);
            return summary with { Missing = missing };
        }

        private static TableInventorySummary Summarize(List<TableScopeSummaryRow> rows) => new(
            Total: rows.Count(r => !r.IsMissing),
            DirectPersonal: rows.Count(r => !r.IsMissing && r.Category == TableCategory.DirectPersonal),
            LinkedPersonal: rows.Count(r => !r.IsMissing && r.Category == TableCategory.LinkedPersonal),
            NonPersonal: rows.Count(r => !r.IsMissing && r.Category == TableCategory.NonPersonal),
            Unknown: rows.Count(r => !r.IsMissing && r.Category == TableCategory.Unknown),
            HighSensitivity: rows.Count(r => !r.IsMissing && r.Sensitivity == TableSensitivity.High),
            PossibleBackups: rows.Count(r => !r.IsMissing && r.IsPossibleBackup),
            InScope: rows.Count(r => !r.IsMissing && r.Decision == ScopeDecision.InScope),
            OutOfScope: rows.Count(r => !r.IsMissing && r.Decision == ScopeDecision.OutOfScope),
            Pending: rows.Count(r => !r.IsMissing && r.Decision == ScopeDecision.Pending),
            NeedsReReview: rows.Count(r => !r.IsMissing && r.NeedsReReview),
            Missing: rows.Count(r => r.IsMissing));

        private static List<string> ReadList(string json)
        {
            try
            {
                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            catch (JsonException)
            {
                return new List<string>();
            }
        }

        private static TableScopeResponse MapToResponse(TableScope t) => new(
            t.Id,
            t.DataSourceId,
            t.DataSource?.SourceName ?? string.Empty,
            t.DataSource?.OrgUnitId,
            t.SchemaName,
            t.TableName,
            t.ObjectType,
            t.ApproxRowCount,
            t.ColumnCount,
            t.SuggestedCategory,
            t.Sensitivity,
            t.IsPossibleBackup,
            ReadList(t.ReasonsJson),
            ReadList(t.PersonalColumnsJson),
            t.Decision,
            t.ExclusionReason,
            t.DecidedByUserId,
            t.DecidedAtUtc,
            t.NeedsReReview,
            t.IsMissingInLatestScan,
            t.LastScannedAtUtc);
    }
}
