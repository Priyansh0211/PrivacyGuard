using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Connectors;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.Services.Inventory;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 3 of the Direct DB connector: column-level mapping suggestions for in-scope tables,
    /// review (accept / reject / bulk accept / CSV round trip) and lookup keys.
    /// Accepting a suggestion creates a normal SchemaFieldMapping through ISchemaFieldMappingService,
    /// so every existing validation still applies.
    /// </summary>
    public class ColumnSuggestionService : IColumnSuggestionService
    {
        private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";

        private const int SampleRows = 100;
        private const int MaxSampledColumnsPerTable = 40;
        private const int MaxTablesToSample = 300;
        private const int MaxCsvBytes = 2 * 1024 * 1024;
        private const int MaxCsvRows = 5000;

        private static readonly Regex IdentifierPattern = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        private static readonly string[] CsvHeader =
        {
            "SuggestionId", "Source", "Schema", "Table", "Column", "DataType",
            "SuggestedField", "Classification", "Confidence", "Tier", "SuggestedAction", "TableLookupKey",
            "Status", "Reasons",
            "Decision", "FieldOverride", "ActionOverride", "LookupKeyOverride", "RetentionBasis"
        };

        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _protector;
        private readonly ISourceConnectorFactory _connectors;
        private readonly ConnectorNetworkGuard _networkGuard;
        private readonly ISchemaFieldMappingService _mappingService;
        private readonly bool _samplingEnabled;
        private readonly ILogger<ColumnSuggestionService> _logger;

        public ColumnSuggestionService(
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider,
            ISourceConnectorFactory connectors,
            ConnectorNetworkGuard networkGuard,
            ISchemaFieldMappingService mappingService,
            IConfiguration configuration,
            ILogger<ColumnSuggestionService> logger)
        {
            _context = context;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
            _connectors = connectors;
            _networkGuard = networkGuard;
            _mappingService = mappingService;
            _samplingEnabled = configuration.GetValue<bool?>("Connectors:SampleValuesForSuggestions") ?? true;
            _logger = logger;
        }

        // ====================================================================================
        // Generate
        // ====================================================================================

        public async Task<GenerateSuggestionsResult> GenerateAsync(
            Guid organizationId,
            Guid dataSourceId,
            bool sampleValues,
            CancellationToken cancellationToken = default,
            bool keepSampledScores = false)
        {
            var ds = await LoadSourceAsync(organizationId, dataSourceId, cancellationToken);

            var allTables = await _context.TableScopes
                .Where(t => t.DataSourceId == ds.Id && t.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);

            var inScope = allTables
                .Where(t => t.Decision == ScopeDecision.InScope && !t.IsMissingInLatestScan)
                .ToList();
            if (inScope.Count == 0)
                throw new InvalidOperationException("No tables are in scope for this source. Scan it and mark tables In scope first (Step 2).");

            var personalTableKeys = new HashSet<string>(
                allTables.Where(t => t.SuggestedCategory == TableCategory.DirectPersonal)
                         .Select(t => TableClassifier.Key(t.SchemaName, t.TableName)),
                StringComparer.OrdinalIgnoreCase);

            var connector = _connectors.Get(ds.DbType);
            var connStr = await ResolveDiscoveryConnectionAsync(ds, connector, cancellationToken);

            List<SourceColumn> columns;
            List<SourceForeignKey> foreignKeys;
            try
            {
                columns = await connector.GetColumnsAsync(connStr, null, null, cancellationToken);
                foreignKeys = await connector.GetForeignKeysAsync(connStr, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Reading metadata failed for data source {DataSourceId}", ds.Id);
                throw new InvalidOperationException("Unable to read the columns: " + connector.DescribeFailure(ex));
            }

            var columnsByTable = columns
                .GroupBy(c => TableClassifier.Key(c.SchemaName, c.TableName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<SourceColumn>)g.ToList(), StringComparer.OrdinalIgnoreCase);
            var fksByTable = foreignKeys
                .GroupBy(f => TableClassifier.Key(f.SchemaName, f.TableName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<SourceForeignKey>)g.ToList(), StringComparer.OrdinalIgnoreCase);

            var existing = await _context.ColumnSuggestions
                .Where(s => s.DataSourceId == ds.Id && s.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);
            var existingByKey = existing.ToDictionary(s => ColumnKey(s.SchemaName, s.TableName, s.ColumnName), StringComparer.OrdinalIgnoreCase);

            var mappings = await _context.SchemaFieldMappings
                .Where(m => m.DataSourceId == ds.Id && m.OrganizationId == organizationId && m.IsActive)
                .Select(m => new { m.Id, m.SchemaName, m.TableName, m.ColumnName })
                .ToListAsync(cancellationToken);
            var mappingByKey = mappings
                .GroupBy(m => ColumnKey(m.SchemaName, m.TableName, m.ColumnName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            var doSample = sampleValues && _samplingEnabled;
            var now = DateTime.UtcNow;
            var produced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int tablesSampled = 0, sampleFailed = 0, newCount = 0, total = 0;

            foreach (var table in inScope)
            {
                var tableKey = TableClassifier.Key(table.SchemaName, table.TableName);
                if (!columnsByTable.TryGetValue(tableKey, out var tableColumns) || tableColumns.Count == 0)
                    continue;

                IReadOnlyDictionary<string, IReadOnlyList<string?>>? samples = null;
                if (doSample && tablesSampled + sampleFailed < MaxTablesToSample)
                {
                    var sampleColumns = tableColumns
                        .Where(c => ColumnSuggestionEngine.IsTextType(c.DataType) || ColumnSuggestionEngine.IsNumericType(c.DataType)
                                    || ColumnSuggestionEngine.IsDateType(c.DataType))
                        .Take(MaxSampledColumnsPerTable)
                        .Select(c => c.ColumnName)
                        .ToList();

                    if (sampleColumns.Count > 0)
                    {
                        try
                        {
                            var raw = await connector.SampleValuesAsync(
                                connStr, table.SchemaName, table.TableName, sampleColumns, SampleRows, cancellationToken);
                            samples = raw.ToDictionary(
                                kv => kv.Key, kv => (IReadOnlyList<string?>)kv.Value, StringComparer.OrdinalIgnoreCase);
                            tablesSampled++;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                        {
                            // Never log the exception message here: some drivers echo values in it.
                            _logger.LogWarning("Value sampling failed for a table of data source {DataSourceId} ({ExceptionType}); continuing with names only.",
                                ds.Id, ex.GetType().Name);
                            sampleFailed++;
                        }
                    }
                }

                var suggestions = ColumnSuggestionEngine.Suggest(new EngineTableInput(
                    table.SchemaName,
                    table.TableName,
                    table.SuggestedCategory,
                    tableColumns,
                    fksByTable.TryGetValue(tableKey, out var tfks) ? tfks : Array.Empty<SourceForeignKey>(),
                    personalTableKeys,
                    samples));
                samples = null; // drop sampled values as soon as the engine is done with them

                // A names-only refresh must not replace a guess that was made with sampled values.
                if (!table.LookupKeyConfirmed && !(keepSampledScores && !string.IsNullOrEmpty(table.LookupKeyColumn)))
                    table.LookupKeyColumn = ColumnSuggestionEngine.BestLookupKey(suggestions);

                foreach (var s in suggestions)
                {
                    var key = ColumnKey(table.SchemaName, table.TableName, s.Column.ColumnName);
                    if (!produced.Add(key)) continue;
                    total++;

                    if (!existingByKey.TryGetValue(key, out var row))
                    {
                        row = new ColumnSuggestion
                        {
                            OrganizationId = organizationId,
                            DataSourceId = ds.Id,
                            SchemaName = table.SchemaName,
                            TableName = table.TableName,
                            ColumnName = s.Column.ColumnName,
                            CreatedAtUtc = now
                        };
                        _context.ColumnSuggestions.Add(row);
                        newCount++;
                    }
                    else
                    {
                        row.UpdatedAtUtc = now;
                    }

                    // Names-only refresh over a row that was scored from sampled values: the column name is the
                    // row's key, so if the data type is also unchanged, keep the better, sample-based result.
                    var keepScore = keepSampledScores
                                    && row.PatternMatchRatio.HasValue
                                    && string.Equals(row.DataType, Truncate(s.Column.DataType, 64), StringComparison.OrdinalIgnoreCase);

                    row.TableScopeId = table.Id;
                    row.DataType = Truncate(s.Column.DataType, 64);
                    row.IsNullable = s.Column.IsNullable;
                    if (!keepScore)
                    {
                        row.SuggestedField = s.Field;
                        row.Classification = s.Classification;
                        row.Confidence = s.Confidence;
                        row.Tier = ColumnSuggestionEngine.TierOf(s.Confidence);
                        row.SuggestedAction = s.Action;
                        row.SuggestedMaskStrategy = s.MaskStrategy;
                        row.PatternMatchRatio = s.PatternMatchRatio.HasValue ? Math.Round(s.PatternMatchRatio.Value, 3) : null;
                        row.ReasonsJson = JsonSerializer.Serialize(s.Reasons);
                    }
                    row.LastGeneratedAtUtc = now;
                    row.IsMissing = false;

                    // A column mapped by hand before Step 3 counts as accepted.
                    if (row.Status == SuggestionStatus.Open && mappingByKey.TryGetValue(key, out var mappingId))
                    {
                        row.Status = SuggestionStatus.Accepted;
                        row.AcceptedMappingId = mappingId;
                        row.DecidedAtUtc = now;
                    }

                    // The confirmed lookup key of a table counts as an accepted identifier.
                    if (row.Status == SuggestionStatus.Open && table.LookupKeyConfirmed
                        && s.Classification == DataClassification.Identifier
                        && string.Equals(table.LookupKeyColumn, s.Column.ColumnName, StringComparison.OrdinalIgnoreCase)
                        && s.Action == null)
                    {
                        row.Status = SuggestionStatus.Accepted;
                        row.DecidedAtUtc = now;
                    }
                }
            }

            var missing = 0;
            var inScopeIds = inScope.Select(t => t.Id).ToHashSet();
            foreach (var row in existing)
            {
                if (produced.Contains(ColumnKey(row.SchemaName, row.TableName, row.ColumnName))) continue;
                if (!inScopeIds.Contains(row.TableScopeId)) continue; // out-of-scope tables are hidden, not "missing"
                if (!row.IsMissing)
                {
                    row.IsMissing = true;
                    row.UpdatedAtUtc = now;
                }
                missing++;
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Concurrent suggestion generation for data source {DataSourceId}", ds.Id);
                throw new InvalidOperationException("Suggestions for this source are already being generated. Try again in a minute.");
            }

            var summary = await BuildSummaryAsync(organizationId, ds.Id, cancellationToken);
            return new GenerateSuggestionsResult(ds.Id, inScope.Count, tablesSampled, sampleFailed, total, newCount, missing, summary, now);
        }

        // ====================================================================================
        // Read
        // ====================================================================================

        public async Task<ColumnSuggestionListResponse> GetAsync(
            Guid organizationId,
            ColumnSuggestionQuery query,
            CancellationToken cancellationToken = default)
        {
            await LoadSourceAsync(organizationId, query.DataSourceId, cancellationToken, requireConnector: false);

            var tables = await InScopeTablesQuery(organizationId, query.DataSourceId)
                .AsNoTracking()
                .OrderBy(t => t.SchemaName).ThenBy(t => t.TableName)
                .ToListAsync(cancellationToken);

            var q = VisibleSuggestionsQuery(organizationId, query.DataSourceId).AsNoTracking();
            if (query.TableScopeId.HasValue) q = q.Where(s => s.TableScopeId == query.TableScopeId.Value);
            if (query.Tier.HasValue) q = q.Where(s => s.Tier == query.Tier.Value);
            if (query.Status.HasValue) q = q.Where(s => s.Status == query.Status.Value);
            if (query.Field.HasValue) q = q.Where(s => s.SuggestedField == query.Field.Value);
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var term = query.Search.Trim();
                if (term.Length > 128) term = term[..128];
                q = q.Where(s => s.ColumnName.Contains(term) || s.TableName.Contains(term));
            }

            var items = await q
                .OrderBy(s => s.TableName)
                .ThenBy(s => s.Classification == DataClassification.Identifier ? 0 : 1)
                .ThenByDescending(s => s.Confidence)
                .ThenBy(s => s.ColumnName)
                .ToListAsync(cancellationToken);

            var summary = await BuildSummaryAsync(organizationId, query.DataSourceId, cancellationToken);
            return new ColumnSuggestionListResponse(
                summary,
                tables.Select(MapTable).ToList(),
                items.Select(MapToResponse).ToList());
        }

        // ====================================================================================
        // Accept / reject / reopen
        // ====================================================================================

        public async Task<ColumnSuggestionResponse?> AcceptAsync(
            Guid organizationId,
            Guid suggestionId,
            Guid? userId,
            AcceptColumnSuggestionRequest request,
            CancellationToken cancellationToken = default)
        {
            var suggestion = await LoadSuggestionAsync(organizationId, suggestionId, cancellationToken);
            if (suggestion == null)
                return null;

            await AcceptCoreAsync(organizationId, suggestion, userId, request, cancellationToken);
            return MapToResponse(suggestion);
        }

        public async Task<ColumnSuggestionResponse?> RejectAsync(
            Guid organizationId,
            Guid suggestionId,
            Guid? userId,
            RejectColumnSuggestionRequest request,
            CancellationToken cancellationToken = default)
        {
            var s = await LoadSuggestionAsync(organizationId, suggestionId, cancellationToken);
            if (s == null)
                return null;

            if (s.Status == SuggestionStatus.Accepted)
                throw new InvalidOperationException(
                    "This suggestion is already accepted. Remove its mapping (or change the table's lookup key) first.");

            var reason = request.Reason?.Trim();
            if (reason is { Length: > 300 })
                throw new ArgumentException("The reason can be at most 300 characters.");

            s.Status = SuggestionStatus.Rejected;
            s.RejectionReason = string.IsNullOrEmpty(reason) ? null : reason;
            s.DecidedByUserId = userId;
            s.DecidedAtUtc = DateTime.UtcNow;
            s.UpdatedAtUtc = s.DecidedAtUtc;

            await _context.SaveChangesAsync(cancellationToken);
            return MapToResponse(s);
        }

        public async Task<ColumnSuggestionResponse?> ReopenAsync(
            Guid organizationId,
            Guid suggestionId,
            CancellationToken cancellationToken = default)
        {
            var s = await LoadSuggestionAsync(organizationId, suggestionId, cancellationToken);
            if (s == null)
                return null;

            if (s.Status == SuggestionStatus.Accepted)
                throw new InvalidOperationException("Accepted suggestions cannot be reopened. Remove the mapping instead.");

            s.Status = SuggestionStatus.Open;
            s.RejectionReason = null;
            s.DecidedByUserId = null;
            s.DecidedAtUtc = null;
            s.UpdatedAtUtc = DateTime.UtcNow;

            await _context.SaveChangesAsync(cancellationToken);
            return MapToResponse(s);
        }

        public async Task<BulkAcceptResult> AcceptHighConfidenceAsync(
            Guid organizationId,
            Guid dataSourceId,
            Guid? userId,
            CancellationToken cancellationToken = default)
        {
            await LoadSourceAsync(organizationId, dataSourceId, cancellationToken, requireConnector: false);

            // Identifiers first: they set the lookup keys the other columns need.
            var ids = await VisibleSuggestionsQuery(organizationId, dataSourceId)
                .Where(s => s.Status == SuggestionStatus.Open && s.Tier == ConfidenceTier.High)
                .OrderBy(s => s.Classification == DataClassification.Identifier ? 0 : 1)
                .ThenByDescending(s => s.Confidence)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);

            int accepted = 0, noKey = 0, failed = 0;
            var errors = new List<string>();

            foreach (var id in ids)
            {
                // Load each row fresh: a failed row clears the change tracker (see catch below).
                var s = await LoadSuggestionAsync(organizationId, id, cancellationToken);
                if (s == null || s.Status != SuggestionStatus.Open)
                    continue; // closed by an earlier identifier in this loop

                var table = s.TableScope!;
                if (s.Classification != DataClassification.Identifier && string.IsNullOrWhiteSpace(table.LookupKeyColumn))
                {
                    noKey++;
                    continue;
                }

                // A table has one lookup key: only the identifier Kavach picked for it is bulk-accepted.
                if (s.Classification == DataClassification.Identifier
                    && !string.Equals(table.LookupKeyColumn, s.ColumnName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    await AcceptCoreAsync(organizationId, s, userId, new AcceptColumnSuggestionRequest(), cancellationToken);
                    accepted++;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    failed++;
                    if (errors.Count < 50)
                        errors.Add($"{s.TableName}.{s.ColumnName}: {ex.Message}");
                    _context.ChangeTracker.Clear(); // drop half-done changes before the next row
                }
            }

            return new BulkAcceptResult(accepted, noKey, failed, errors);
        }

        public async Task<TableLookupKeyResponse?> SetLookupKeyAsync(
            Guid organizationId,
            Guid tableScopeId,
            SetLookupKeyRequest request,
            CancellationToken cancellationToken = default)
        {
            var columnName = request.ColumnName?.Trim() ?? string.Empty;
            if (!IdentifierPattern.IsMatch(columnName))
                throw new ArgumentException("Enter a column name made of letters, digits and underscores.");

            var table = await _context.TableScopes
                .Include(t => t.DataSource)
                .FirstOrDefaultAsync(t => t.Id == tableScopeId && t.OrganizationId == organizationId
                                          && t.DataSource != null && t.DataSource.IsActive, cancellationToken);
            if (table == null)
                return null;

            // Check the column exists right now in the live table, and take its exact spelling.
            var connector = _connectors.Get(table.DataSource!.DbType);
            var connStr = await ResolveDiscoveryConnectionAsync(table.DataSource, connector, cancellationToken);
            List<SourceColumn> cols;
            try
            {
                cols = await connector.GetColumnsAsync(connStr, table.SchemaName, table.TableName, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Lookup-key check failed for table scope {TableScopeId}", table.Id);
                throw new InvalidOperationException("Unable to check the column: " + connector.DescribeFailure(ex));
            }

            var match = cols.FirstOrDefault(c =>
                string.Equals(c.SchemaName, table.SchemaName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.TableName, table.TableName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.ColumnName, columnName, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new ArgumentException($"Column '{columnName}' was not found in {table.SchemaName}.{table.TableName}.");

            await ConfirmLookupKeyAsync(table, match.ColumnName, null, null, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return MapTable(table);
        }

        // ====================================================================================
        // CSV export / import
        // ====================================================================================

        public async Task<byte[]> ExportCsvAsync(
            Guid organizationId,
            Guid dataSourceId,
            CancellationToken cancellationToken = default)
        {
            var ds = await LoadSourceAsync(organizationId, dataSourceId, cancellationToken, requireConnector: false);

            var rows = await VisibleSuggestionsQuery(organizationId, dataSourceId)
                .AsNoTracking()
                .Include(s => s.TableScope)
                .OrderBy(s => s.TableName).ThenBy(s => s.ColumnName)
                .ToListAsync(cancellationToken);

            var sb = new StringBuilder();
            sb.Append(CsvUtil.Row(CsvHeader)).Append("\r\n");
            foreach (var s in rows)
            {
                sb.Append(CsvUtil.Row(new[]
                {
                    s.Id.ToString(),
                    ds.SourceName,
                    s.SchemaName,
                    s.TableName,
                    s.ColumnName,
                    s.DataType,
                    s.SuggestedField.ToString(),
                    s.Classification.ToString(),
                    s.Confidence.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    s.Tier.ToString(),
                    s.SuggestedAction?.ToString() ?? "LookupKeyOnly",
                    s.TableScope?.LookupKeyColumn ?? string.Empty,
                    s.Status.ToString(),
                    string.Join(" | ", ReadList(s.ReasonsJson)),
                    string.Empty, string.Empty, string.Empty, string.Empty, string.Empty
                })).Append("\r\n");
            }

            return CsvUtil.ToBytes(sb);
        }

        public async Task<CsvImportResult> ImportCsvAsync(
            Guid organizationId,
            Guid dataSourceId,
            Guid? userId,
            Stream csv,
            CancellationToken cancellationToken = default)
        {
            await LoadSourceAsync(organizationId, dataSourceId, cancellationToken, requireConnector: false);

            string text;
            using (var limited = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await csv.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (limited.Length + read > MaxCsvBytes)
                        throw new ArgumentException("The file is larger than 2 MB.");
                    limited.Write(buffer, 0, read);
                }
                text = Encoding.UTF8.GetString(limited.ToArray());
            }

            var parsed = CsvUtil.Parse(text);
            if (parsed.Count == 0)
                throw new ArgumentException("The file is empty.");
            if (parsed.Count - 1 > MaxCsvRows)
                throw new ArgumentException($"The file has more than {MaxCsvRows} rows.");

            var header = parsed[0].Cells.Select(h => h.Trim()).ToList();
            int Col(string name) => header.FindIndex(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
            int idCol = Col("SuggestionId"), decisionCol = Col("Decision"), fieldCol = Col("FieldOverride"),
                actionCol = Col("ActionOverride"), keyCol = Col("LookupKeyOverride"), basisCol = Col("RetentionBasis");
            if (idCol < 0 || decisionCol < 0)
                throw new ArgumentException("The file must have the SuggestionId and Decision columns. Start from an export.");

            int accepted = 0, rejected = 0, skipped = 0;
            var errors = new List<CsvImportRowError>();

            foreach (var (line, cells) in parsed.Skip(1))
            {
                string Get(int i) => i >= 0 && i < cells.Count ? CsvUtil.Unprotect(cells[i].Trim()) : string.Empty;

                var decision = Get(decisionCol).ToUpperInvariant();
                if (decision.Length == 0)
                {
                    skipped++;
                    continue;
                }

                if (!Guid.TryParse(Get(idCol), out var id))
                {
                    errors.Add(new CsvImportRowError(line, "SuggestionId is not valid."));
                    continue;
                }

                try
                {
                    var s = await LoadSuggestionAsync(organizationId, id, cancellationToken);
                    if (s == null || s.DataSourceId != dataSourceId)
                    {
                        errors.Add(new CsvImportRowError(line, "Suggestion not found for this source."));
                        continue;
                    }

                    if (decision is "ACCEPT" or "A" or "YES" or "Y")
                    {
                        if (s.Status == SuggestionStatus.Accepted) { skipped++; continue; }

                        var fieldText = Get(fieldCol);
                        PersonalDataField? field = null;
                        if (fieldText.Length > 0)
                        {
                            if (!Enum.TryParse<PersonalDataField>(fieldText, true, out var f) || !Enum.IsDefined(f))
                                throw new ArgumentException($"Unknown FieldOverride '{fieldText}'.");
                            field = f;
                        }

                        var actionText = Get(actionCol);
                        ErasureActionType? action = null;
                        var retain = false;
                        if (actionText.Length > 0)
                        {
                            if (string.Equals(actionText, "Retain", StringComparison.OrdinalIgnoreCase))
                                retain = true;
                            else if (Enum.TryParse<ErasureActionType>(actionText, true, out var a) && Enum.IsDefined(a))
                                action = a;
                            else
                                throw new ArgumentException($"Unknown ActionOverride '{actionText}'. Use Mask, Nullify, Delete or Retain.");
                        }

                        var keyText = Get(keyCol);
                        var basis = Get(basisCol);
                        await AcceptCoreAsync(organizationId, s, userId,
                            new AcceptColumnSuggestionRequest(field, action, null,
                                keyText.Length > 0 ? keyText : null, retain, basis.Length > 0 ? basis : null),
                            cancellationToken);
                        accepted++;
                    }
                    else if (decision is "REJECT" or "R" or "NO" or "N")
                    {
                        if (s.Status == SuggestionStatus.Rejected) { skipped++; continue; }
                        await RejectAsync(organizationId, id, userId, new RejectColumnSuggestionRequest("Rejected via CSV import"), cancellationToken);
                        rejected++;
                    }
                    else
                    {
                        errors.Add(new CsvImportRowError(line, $"Decision '{decision}' is not ACCEPT or REJECT."));
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    errors.Add(new CsvImportRowError(line, ex.Message));
                    _context.ChangeTracker.Clear();
                }

                if (errors.Count >= 200)
                {
                    errors.Add(new CsvImportRowError(line, "Stopped after 200 errors."));
                    break;
                }
            }

            return new CsvImportResult(accepted, rejected, skipped, errors);
        }

        // ====================================================================================
        // Core
        // ====================================================================================

        /// <summary>
        /// Accepts one suggestion inside a transaction: the mapping and the suggestion's new
        /// status are saved together or not at all.
        /// </summary>
        private async Task AcceptCoreAsync(
            Guid organizationId,
            ColumnSuggestion s,
            Guid? userId,
            AcceptColumnSuggestionRequest request,
            CancellationToken cancellationToken)
        {
            if (s.Status == SuggestionStatus.Accepted)
                return;
            if (s.IsMissing)
                throw new InvalidOperationException("This column was not found in the last generate. Generate suggestions again.");

            var table = s.TableScope ?? await _context.TableScopes.FirstAsync(t => t.Id == s.TableScopeId, cancellationToken);
            if (table.Decision != ScopeDecision.InScope)
                throw new InvalidOperationException("The table is no longer in scope.");

            var field = request.Field ?? s.SuggestedField;
            if (!Enum.IsDefined(field))
                throw new ArgumentException("Unknown field.");

            var now = DateTime.UtcNow;
            var isIdentifier = field == PersonalDataField.PersonIdentifier;

            await using var tx = await _context.Database.BeginTransactionAsync(cancellationToken);

            Guid? mappingId = null;

            if (isIdentifier)
            {
                var action = request.Action ?? s.SuggestedAction;
                if (action is not (null or ErasureActionType.Delete))
                    throw new ArgumentException("An identifier is either the lookup key or deleted with its rows; it cannot be masked.");

                await ConfirmLookupKeyAsync(table, s.ColumnName, s.Id, userId, cancellationToken);

                if (action == ErasureActionType.Delete)
                {
                    mappingId = await CreateOrLinkMappingAsync(organizationId, s, s.ColumnName, ErasureActionType.Delete,
                        MaskStrategyType.None, false, null, field, DataClassification.Identifier, cancellationToken);
                }
            }
            else
            {
                var lookupKey = string.IsNullOrWhiteSpace(request.LookupKeyColumn)
                    ? table.LookupKeyColumn
                    : request.LookupKeyColumn.Trim();
                if (string.IsNullOrWhiteSpace(lookupKey))
                    throw new InvalidOperationException(
                        $"{table.TableName} has no lookup key yet. Accept its identifier suggestion or set the lookup key first.");
                if (string.Equals(lookupKey, s.ColumnName, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("A column cannot be its own lookup key. Use Delete on the identifier instead.");

                var retain = request.Retain;
                var action = retain ? ErasureActionType.Mask : request.Action ?? s.SuggestedAction ?? ErasureActionType.Mask;
                var mask = action == ErasureActionType.Mask
                    ? request.MaskStrategy is { } m && m != MaskStrategyType.None
                        ? m
                        : s.SuggestedMaskStrategy != MaskStrategyType.None ? s.SuggestedMaskStrategy : MaskStrategyType.RowUniqueToken
                    : MaskStrategyType.None;

                var classification = ColumnSuggestionEngine.IsSensitiveField(field) ? DataClassification.Sensitive : DataClassification.Personal;

                mappingId = await CreateOrLinkMappingAsync(organizationId, s, lookupKey, action, mask, retain,
                    request.RetentionBasis, field, classification, cancellationToken);

                // Using the table's suggested key for a real mapping confirms it.
                if (!table.LookupKeyConfirmed && string.Equals(table.LookupKeyColumn, lookupKey, StringComparison.OrdinalIgnoreCase))
                    await ConfirmLookupKeyAsync(table, lookupKey, null, userId, cancellationToken);
            }

            s.Status = SuggestionStatus.Accepted;
            s.AcceptedMappingId = mappingId;
            s.RejectionReason = null;
            s.DecidedByUserId = userId;
            s.DecidedAtUtc = now;
            s.UpdatedAtUtc = now;

            await _context.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        /// <summary>Creates the SchemaFieldMapping through the existing service, or links one that already exists.</summary>
        private async Task<Guid> CreateOrLinkMappingAsync(
            Guid organizationId,
            ColumnSuggestion s,
            string lookupKey,
            ErasureActionType action,
            MaskStrategyType mask,
            bool retain,
            string? retentionBasis,
            PersonalDataField field,
            DataClassification classification,
            CancellationToken cancellationToken)
        {
            var existing = await _context.SchemaFieldMappings.FirstOrDefaultAsync(m =>
                m.DataSourceId == s.DataSourceId && m.OrganizationId == organizationId && m.IsActive
                && m.SchemaName == s.SchemaName && m.TableName == s.TableName && m.ColumnName == s.ColumnName,
                cancellationToken);

            Guid id;
            if (existing != null)
            {
                id = existing.Id;
            }
            else
            {
                var created = await _mappingService.CreateAsync(organizationId, new CreateSchemaFieldMappingRequest(
                    s.DataSourceId,
                    null,
                    s.SchemaName,
                    s.TableName,
                    s.ColumnName,
                    s.DataType,
                    lookupKey,
                    action,
                    mask,
                    retain ? retentionBasis : null,
                    retain), cancellationToken);
                id = created.Id;
            }

            var entity = await _context.SchemaFieldMappings.FirstAsync(m => m.Id == id, cancellationToken);
            entity.CanonicalField = field;
            entity.Classification = classification;
            entity.SuggestionConfidence = s.Confidence;
            entity.CreatedFromSuggestionId ??= s.Id;
            return id;
        }

        /// <summary>
        /// Makes a column the table's confirmed lookup key. Open identifier suggestions on other
        /// columns of a direct-personal table are closed, since a table has one lookup key.
        /// </summary>
        private async Task ConfirmLookupKeyAsync(
            TableScope table, string columnName, Guid? acceptedSuggestionId, Guid? userId, CancellationToken cancellationToken)
        {
            table.LookupKeyColumn = columnName;
            table.LookupKeyConfirmed = true;
            table.UpdatedAtUtc = DateTime.UtcNow;

            var identifiers = await _context.ColumnSuggestions
                .Where(x => x.TableScopeId == table.Id && x.Classification == DataClassification.Identifier
                            && x.Status == SuggestionStatus.Open && x.SuggestedAction == null)
                .ToListAsync(cancellationToken);

            foreach (var other in identifiers)
            {
                if (other.Id == acceptedSuggestionId) continue;

                if (string.Equals(other.ColumnName, columnName, StringComparison.OrdinalIgnoreCase))
                {
                    other.Status = SuggestionStatus.Accepted;
                    other.RejectionReason = null;
                }
                else
                {
                    other.Status = SuggestionStatus.Rejected;
                    other.RejectionReason = $"{columnName} is the lookup key of this table.";
                }
                other.DecidedByUserId = userId;
                other.DecidedAtUtc = DateTime.UtcNow;
                other.UpdatedAtUtc = other.DecidedAtUtc;
            }
        }

        // ====================================================================================
        // Helpers
        // ====================================================================================

        private async Task<DataSourceConfig> LoadSourceAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken, bool requireConnector = true)
        {
            var ds = await _context.DataSourceConfigs
                .FirstOrDefaultAsync(x => x.Id == dataSourceId && x.OrganizationId == organizationId && x.IsActive, cancellationToken)
                ?? throw new KeyNotFoundException("Data source not found.");

            if (requireConnector)
            {
                if (ds.DbType == DataSourceDbType.Internal || !_connectors.Supports(ds.DbType))
                    throw new InvalidOperationException($"Column suggestions are not available for '{ds.DbType}' sources.");
                if (ds.ConnectionMode != ConnectorModes.DirectTls)
                    throw new InvalidOperationException($"Connection mode '{ds.ConnectionMode}' is not available yet.");
            }
            return ds;
        }

        private async Task<ColumnSuggestion?> LoadSuggestionAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
            await _context.ColumnSuggestions
                .Include(s => s.TableScope)
                .ThenInclude(t => t!.DataSource)
                .FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == organizationId
                                          && s.TableScope != null && s.TableScope.DataSource != null
                                          && s.TableScope.DataSource.IsActive, cancellationToken);

        private IQueryable<TableScope> InScopeTablesQuery(Guid organizationId, Guid dataSourceId) =>
            _context.TableScopes.Where(t => t.OrganizationId == organizationId && t.DataSourceId == dataSourceId
                                            && t.Decision == ScopeDecision.InScope && !t.IsMissingInLatestScan);

        private IQueryable<ColumnSuggestion> VisibleSuggestionsQuery(Guid organizationId, Guid dataSourceId) =>
            _context.ColumnSuggestions.Where(s => s.OrganizationId == organizationId && s.DataSourceId == dataSourceId
                                                  && !s.IsMissing && s.TableScope != null
                                                  && s.TableScope.Decision == ScopeDecision.InScope
                                                  && !s.TableScope.IsMissingInLatestScan);

        private async Task<ColumnSuggestionSummary> BuildSummaryAsync(Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken)
        {
            var rows = await VisibleSuggestionsQuery(organizationId, dataSourceId)
                .AsNoTracking()
                .Select(s => new { s.Tier, s.Status })
                .ToListAsync(cancellationToken);

            var tables = await InScopeTablesQuery(organizationId, dataSourceId)
                .AsNoTracking()
                .Select(t => t.LookupKeyColumn)
                .ToListAsync(cancellationToken);

            return new ColumnSuggestionSummary(
                rows.Count,
                rows.Count(r => r.Tier == ConfidenceTier.High),
                rows.Count(r => r.Tier == ConfidenceTier.Medium),
                rows.Count(r => r.Tier == ConfidenceTier.Low),
                rows.Count(r => r.Status == SuggestionStatus.Open),
                rows.Count(r => r.Status == SuggestionStatus.Accepted),
                rows.Count(r => r.Status == SuggestionStatus.Rejected),
                tables.Count,
                tables.Count(string.IsNullOrWhiteSpace));
        }

        private async Task<string> ResolveDiscoveryConnectionAsync(
            DataSourceConfig ds, ISourceConnector connector, CancellationToken cancellationToken)
        {
            var protectedConn = ds.EncryptedDiscoveryConnStr ?? ds.EncryptedExecutionConnStr;
            if (string.IsNullOrWhiteSpace(protectedConn))
                throw new InvalidOperationException("No read-only login is saved for this data source.");

            string connStr;
            try
            {
                connStr = _protector.Unprotect(protectedConn);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                throw new InvalidOperationException(
                    "The saved login can no longer be decrypted. Edit the data source and enter the password again.");
            }

            connector.Validate(connStr);
            await _networkGuard.EnsureAllowedAsync(connector.Parse(connStr).Host, cancellationToken);
            return connStr;
        }

        private static string ColumnKey(string schema, string table, string column) => $"{schema}.{table}.{column}";

        private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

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

        private static TableLookupKeyResponse MapTable(TableScope t) => new(
            t.Id, t.SchemaName, t.TableName, t.SuggestedCategory, t.LookupKeyColumn, t.LookupKeyConfirmed);

        private static ColumnSuggestionResponse MapToResponse(ColumnSuggestion s) => new(
            s.Id,
            s.DataSourceId,
            s.TableScopeId,
            s.SchemaName,
            s.TableName,
            s.ColumnName,
            s.DataType,
            s.IsNullable,
            s.SuggestedField,
            s.Classification,
            s.Confidence,
            s.Tier,
            s.SuggestedAction,
            s.SuggestedMaskStrategy,
            s.PatternMatchRatio,
            ReadList(s.ReasonsJson),
            s.Status,
            s.RejectionReason,
            s.AcceptedMappingId,
            s.DecidedAtUtc,
            s.IsMissing);
    }
}
