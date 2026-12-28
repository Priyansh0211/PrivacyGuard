using System.Text.Json;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Erasure on Direct DB sources, done by the system owner, never by Kavach.
    ///   1. While the job runs: read (read-only login) the approved columns of the person's rows, by the person's
    ///      key in that system. Store what to do and keyed hashes of the values seen (no personal data).
    ///   2. The owner masks / clears the values in their own system and presses "Done".
    ///   3. Kavach reads again. If none of the old values is still there, the task is complete and the job finishes
    ///      (certificate, privacy request closed). If the source cannot be read, the owner may confirm with a note.
    /// </summary>
    public sealed class ErasureTaskService : IErasureTaskService
    {
        private const int MaxRowsPerTable = 1000;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly IComplianceJobRepository _jobs;
        private readonly ISourceConnectionResolver _connections;
        private readonly IPrincipalIdentityMapService _identityMaps;
        private readonly IIdentityKeyHasher _hasher;
        private readonly ILogger<ErasureTaskService> _logger;

        public ErasureTaskService(
            IComplianceJobRepository jobs,
            ISourceConnectionResolver connections,
            IPrincipalIdentityMapService identityMaps,
            IIdentityKeyHasher hasher,
            ILogger<ErasureTaskService> logger)
        {
            _jobs = jobs;
            _connections = connections;
            _identityMaps = identityMaps;
            _hasher = hasher;
            _logger = logger;
        }

        // ------------------------------------------------------------------ 1. make the task

        public async Task<ErasureTaskBuildResult> BuildAsync(ComplianceJob job, DataSourceConfig dataSource,
            IReadOnlyList<SchemaFieldMapping> eraseMappings, IReadOnlyList<SchemaFieldMapping> keepMappings,
            CancellationToken cancellationToken)
        {
            if (!job.DataPrincipalId.HasValue)
                return new ErasureTaskBuildResult(false, true, "This job has no person; an erasure task needs one.", null, 0);

            var keys = await _identityMaps.GetExternalKeysAsync(job.OrganizationId, job.DataPrincipalId.Value, dataSource.Id, cancellationToken);
            var plan = new ErasureTaskPlan();
            if (keys.Count == 0)
            {
                plan.Notes.Add("The person has no key in this system, so Kavach found no rows here.");
                return new ErasureTaskBuildResult(true, false, null, plan, 0);
            }

            var (tables, error, permanent) = await ReadAsync(job.OrganizationId, dataSource, eraseMappings, keys, cancellationToken);
            if (error != null)
                return new ErasureTaskBuildResult(false, permanent, error, null, 0);

            // Kept (exempt) columns are listed with their reason, so the owner does not clear them by mistake.
            foreach (var t in tables!)
            {
                t.Kept = keepMappings
                    .Where(m => Same(m.SchemaName, t.Schema) && Same(m.TableName, t.Table))
                    .Select(m => new ErasureTaskKeptColumn { Name = m.ColumnName, Reason = m.StatutoryRetentionBasis })
                    .ToList();
                if (t.Truncated)
                    plan.Notes.Add($"{t.Schema}.{t.Table}: more than {MaxRowsPerTable} rows for this person; the check covers the first {MaxRowsPerTable}.");
            }

            plan.Tables = tables.Where(t => t.RowsFound > 0).ToList();
            var rows = plan.Tables.Sum(t => t.RowsFound);
            if (rows == 0)
                plan.Notes.Add("The person's key is linked, but no rows with values to erase were found.");
            return new ErasureTaskBuildResult(true, false, null, plan, rows);
        }

        // ------------------------------------------------------------------ list / detail

        public async Task<PagedResult<ErasureTaskListItem>> ListAsync(Guid organizationId, bool openOnly, int? page, int? pageSize,
            CancellationToken cancellationToken)
        {
            var (p, s) = Paging.Normalize(page, pageSize, defaultPageSize: 20, maxPageSize: 100);
            var (rows, total) = await _jobs.GetErasureTasksPageAsync(organizationId, openOnly, p, s, cancellationToken);
            return new PagedResult<ErasureTaskListItem> { Items = rows, TotalCount = total, Page = p, PageSize = s };
        }

        public Task<int> CountOpenAsync(Guid organizationId, CancellationToken cancellationToken) =>
            _jobs.CountOpenErasureTasksAsync(organizationId, cancellationToken);

        public async Task<ErasureTaskDetail?> GetAsync(Guid organizationId, Guid stepId, CancellationToken cancellationToken)
        {
            var step = await _jobs.GetStepWithJobAsync(stepId, organizationId, cancellationToken);
            if (step?.ManualTaskJson == null || step.ComplianceJob == null)
                return null;

            var plan = Parse(step.ManualTaskJson);
            var item = (await _jobs.GetErasureTasksPageAsync(organizationId, openOnly: false, 1, 1, cancellationToken, stepId))
                .Rows.FirstOrDefault();
            if (item == null) return null;

            var keys = step.ComplianceJob.DataPrincipalId.HasValue
                ? await _identityMaps.GetExternalKeysAsync(organizationId, step.ComplianceJob.DataPrincipalId.Value, step.DataSourceId, cancellationToken)
                : new List<string>();

            var tables = plan.Tables.Select(t => new ErasureTaskTableView(
                t.Schema, t.Table, t.KeyColumn, t.RowsFound, t.Truncated,
                t.Columns.Select(c => new ErasureTaskColumnView(c.Name, c.Action, c.Field, c.ValuesFound)).ToList(),
                t.Kept)).ToList();

            return new ErasureTaskDetail(item, keys, tables, plan.Notes);
        }

        // ------------------------------------------------------------------ 3. check and complete

        public async Task<ErasureTaskCheckResult?> CheckAsync(Guid organizationId, Guid stepId, CancellationToken cancellationToken)
        {
            var step = await _jobs.GetStepWithJobAsync(stepId, organizationId, cancellationToken);
            if (step?.ManualTaskJson == null || step.ComplianceJob == null || step.DataSource == null)
                return null;
            return await VerifyAsync(step, cancellationToken);
        }

        public async Task<ErasureTaskDoneResult?> MarkDoneAsync(Guid organizationId, Guid stepId, Guid? userId,
            ErasureTaskDoneRequest request, CancellationToken cancellationToken)
        {
            var step = await _jobs.GetStepWithJobAsync(stepId, organizationId, cancellationToken);
            if (step?.ManualTaskJson == null || step.ComplianceJob == null || step.DataSource == null)
                return null;
            if (step.Status != ComplianceStepStatus.AwaitingAction)
                throw new InvalidOperationException("This task is not waiting for the owner any more.");

            var note = request.Note?.Trim();
            if (request.ConfirmWithoutCheck && string.IsNullOrWhiteSpace(note))
                throw new ArgumentException("Write what was done (and why Kavach could not check it) when you confirm without a check.");

            var check = await VerifyAsync(step, cancellationToken);
            var accept = check.Verified || request.ConfirmWithoutCheck;
            if (!accept)
                return new ErasureTaskDoneResult(false, check);

            var now = DateTime.UtcNow;
            step.Status = ComplianceStepStatus.Completed;
            step.VerifiedZeroAfter = check.Verified;
            step.AffectedRows = step.MatchedRows;
            step.CompletedAtUtc = now;
            step.ManualTaskDoneAtUtc = now;
            step.ManualTaskDoneByUserId = userId;
            step.ManualTaskNote = Shorten(note, 1000);
            step.ErrorSanitized = check.Verified
                ? "Done by the system owner; Kavach checked the source and found none of the values."
                : Shorten("Confirmed by the system owner without a Kavach check: " + check.Message, 1000);
            await _jobs.UpdateStepAsync(step, cancellationToken);

            // When every task of the job is done, the worker completes the job (certificate, privacy request).
            await _jobs.RequeueAfterManualTaskAsync(step.ComplianceJobId, organizationId, cancellationToken);
            return new ErasureTaskDoneResult(true, check);
        }

        private async Task<ErasureTaskCheckResult> VerifyAsync(ComplianceJobStep step, CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            var plan = Parse(step.ManualTaskJson!);
            if (plan.Tables.Count == 0)
                return new ErasureTaskCheckResult(true, true, "Nothing was found for this person in this system.", new(), now);

            var job = step.ComplianceJob!;
            var keys = await _identityMaps.GetExternalKeysAsync(job.OrganizationId, job.DataPrincipalId!.Value, step.DataSourceId, cancellationToken);

            // Read the same columns again; a value counts as "still there" when its keyed hash was seen before.
            var mappings = plan.Tables.SelectMany(t => t.Columns.Select(c => new SchemaFieldMapping
            {
                SchemaName = t.Schema, TableName = t.Table, LookupKeyColumn = t.KeyColumn, ColumnName = c.Name
            })).ToList();

            var (current, error, _) = await ReadAsync(job.OrganizationId, step.DataSource!, mappings, keys, cancellationToken);
            if (error != null)
                return new ErasureTaskCheckResult(false, false, "Kavach could not read the source to check: " + error, new(), now);

            var remaining = new List<ErasureTaskRemaining>();
            foreach (var before in plan.Tables)
            {
                var after = current!.FirstOrDefault(t => Same(t.Schema, before.Schema) && Same(t.Table, before.Table));
                if (after == null) continue;
                foreach (var col in before.Columns)
                {
                    var old = col.ValueHashes.ToHashSet(StringComparer.Ordinal);
                    var still = after.Columns.FirstOrDefault(c => Same(c.Name, col.Name))?.ValueHashes.Count(old.Contains) ?? 0;
                    if (still > 0) remaining.Add(new ErasureTaskRemaining($"{before.Schema}.{before.Table}", col.Name, still));
                }
            }

            return remaining.Count == 0
                ? new ErasureTaskCheckResult(true, true, "Checked: none of the person's old values is in the source any more.", remaining, now)
                : new ErasureTaskCheckResult(true, false,
                    $"Still found: {string.Join(", ", remaining.Select(r => $"{r.Table}.{r.Column} ({r.Values})"))}.", remaining, now);
        }

        // ------------------------------------------------------------------ read-only helper

        private async Task<(List<ErasureTaskTable>? Tables, string? Error, bool Permanent)> ReadAsync(
            Guid organizationId, DataSourceConfig dataSource, IReadOnlyList<SchemaFieldMapping> mappings,
            IReadOnlyList<string> keys, CancellationToken cancellationToken)
        {
            ResolvedSourceConnection connection;
            try
            {
                connection = await _connections.ResolveDiscoveryAsync(dataSource, "Erasure task", cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return (null, ex.Message, true);
            }

            var result = new List<ErasureTaskTable>();
            var groups = mappings
                .Where(m => !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
                .GroupBy(m => $"{m.SchemaName}.{m.TableName}|{m.LookupKeyColumn}".ToLowerInvariant())
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                var first = group.First();
                var cols = group.GroupBy(m => m.ColumnName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

                List<Dictionary<string, string?>> rows;
                try
                {
                    rows = await connection.Connector.ReadRowsByKeyAsync(connection.ConnectionString, first.SchemaName, first.TableName,
                        first.LookupKeyColumn, cols.Select(c => c.ColumnName).ToList(), keys, MaxRowsPerTable + 1, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Erasure task could not read {Schema}.{Table} of data source {DataSourceId}.",
                        first.SchemaName, first.TableName, dataSource.Id);
                    return (null, $"{first.SchemaName}.{first.TableName}: {connection.Connector.DescribeFailure(ex)}", false);
                }

                var table = new ErasureTaskTable
                {
                    Schema = first.SchemaName,
                    Table = first.TableName,
                    KeyColumn = first.LookupKeyColumn,
                    Truncated = rows.Count > MaxRowsPerTable
                };
                rows = rows.Take(MaxRowsPerTable).ToList();

                foreach (var c in cols)
                {
                    var hashes = rows
                        .Select(r => r.TryGetValue(c.ColumnName, out var v) ? v : r.FirstOrDefault(kv => Same(kv.Key, c.ColumnName)).Value)
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .Select(v => _hasher.ComputeHash(organizationId, dataSource.Id, $"{first.SchemaName}.{first.TableName}.{c.ColumnName}\u001f{v!.Trim()}"))
                        .Distinct(StringComparer.Ordinal)
                        .ToList();

                    table.Columns.Add(new ErasureTaskColumn
                    {
                        Name = c.ColumnName,
                        Action = ActionFor(c),
                        Field = c.CanonicalField?.ToString(),
                        ValuesFound = hashes.Count,
                        ValueHashes = hashes
                    });
                }

                // A row counts when at least one mapped column still holds a value.
                table.RowsFound = rows.Count(r => cols.Any(c =>
                    !string.IsNullOrWhiteSpace(r.TryGetValue(c.ColumnName, out var v) ? v : r.FirstOrDefault(kv => Same(kv.Key, c.ColumnName)).Value)));
                result.Add(table);
            }

            return (result, null, false);
        }

        // The approved mapping's choice, as an instruction for the owner. Kavach itself changes nothing.
        private static string ActionFor(SchemaFieldMapping m) => m.ActionOnErase switch
        {
            ErasureActionType.Delete => "RemoveRow",
            ErasureActionType.Nullify => "Clear",
            _ => m.MaskStrategy == MaskStrategyType.Null ? "Clear" : "Mask"
        };

        public static string ToJson(ErasureTaskPlan plan) => JsonSerializer.Serialize(plan, Json);

        private static ErasureTaskPlan Parse(string json) =>
            JsonSerializer.Deserialize<ErasureTaskPlan>(json, Json) ?? new ErasureTaskPlan();

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string? Shorten(string? value, int max) =>
            value == null ? null : value.Length <= max ? value : value[..(max - 3)] + "...";
    }
}
