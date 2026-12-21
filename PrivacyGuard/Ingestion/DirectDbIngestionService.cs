using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Npgsql;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.Ingestion
{
    public interface IDirectDbIngestionService
    {
        /// <summary>
        /// Starts reading the people table of an approved data source in keyset pages of ChunkSize rows.
        /// Throws InvalidOperationException (safe to show) when the source cannot be used.
        /// </summary>
        Task<IngestionJobInfo> StartAsync(Guid organizationId, Guid dataSourceId, string? schemaName, string? tableName,
            Guid? orgUnitId, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Channel 1. Pulls from the customer's database over the read-only login Kavach already stores for the data source,
    /// using keyset pagination (WHERE key &gt; @last ORDER BY key), never OFFSET. The checkpoint is saved in the same
    /// transaction as the staged rows, so a restart continues exactly after the last durable chunk.
    /// </summary>
    public sealed class DirectDbIngestionService : IDirectDbIngestionService, IHostedService
    {
        private sealed record Plan(DataSourceDbType DbType, string SourceName, string Schema, string Table, string KeyColumn,
            string? NameColumn, string? EmailColumn, string? PhoneColumn, string? DobColumn);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ISourceConnectionResolver _resolver;
        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IIngestionJobStore _jobs;
        private readonly IngestionRuntime _runtime;
        private readonly IHostApplicationLifetime _lifetime;
        private readonly ILogger<DirectDbIngestionService> _logger;
        private readonly ConcurrentDictionary<Guid, Task> _runs = new();

        public DirectDbIngestionService(
            IServiceScopeFactory scopeFactory,
            ISourceConnectionResolver resolver,
            IChunkIngestionPipeline pipeline,
            IIngestionJobStore jobs,
            IngestionRuntime runtime,
            IHostApplicationLifetime lifetime,
            ILogger<DirectDbIngestionService> logger)
        {
            _scopeFactory = scopeFactory;
            _resolver = resolver;
            _pipeline = pipeline;
            _jobs = jobs;
            _runtime = runtime;
            _lifetime = lifetime;
            _logger = logger;
        }

        // ------------------------------------------------------------------ start / resume

        public async Task<IngestionJobInfo> StartAsync(Guid organizationId, Guid dataSourceId, string? schemaName, string? tableName,
            Guid? orgUnitId, CancellationToken cancellationToken)
        {
            _runtime.EnsureReady();
            var plan = await BuildPlanAsync(organizationId, dataSourceId, schemaName, tableName, cancellationToken);

            if (await _jobs.HasRunningJobForDataSourceAsync(dataSourceId, cancellationToken))
                throw new InvalidOperationException("An ingestion job for this data source is already running.");

            var jobId = await _jobs.CreateJobAsync(organizationId, orgUnitId, plan.SourceName, IngestionChannels.DirectDb,
                dataSourceId, plan.Schema + "|" + plan.Table, cancellationToken);
            var job = await _jobs.GetJobAsync(jobId, cancellationToken)
                ?? throw new InvalidOperationException("The ingestion job could not be created.");

            Launch(job, plan, null);
            return job;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = Task.Run(() => ResumeAsync(_lifetime.ApplicationStopping));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private async Task ResumeAsync(CancellationToken ct)
        {
            try
            {
                for (var i = 0; i < 120 && !_runtime.Ready; i++)
                {
                    if (!_runtime.Options.Enabled) return;
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                }
                if (!_runtime.Ready) return;

                foreach (var job in await _jobs.GetRunningJobsAsync(IngestionChannels.DirectDb, ct))
                {
                    if (_runs.ContainsKey(job.JobId) || job.DataSourceId == null) continue;
                    try
                    {
                        var detail = (job.SourceDetail ?? string.Empty).Split('|', 2);
                        var plan = await BuildPlanAsync(job.OrganizationId, job.DataSourceId.Value,
                            detail.Length == 2 ? detail[0] : null, detail.Length == 2 ? detail[1] : null, ct);
                        _logger.LogInformation("Resuming Direct DB ingestion job {JobId} from its checkpoint.", job.JobId);
                        Launch(job, plan, job.Checkpoint);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Could not resume ingestion job {JobId}.", job.JobId);
                        await _jobs.FailJobAsync(job.JobId, "Could not resume after restart: " + ex.Message, ct);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Resuming Direct DB ingestion jobs failed.");
            }
        }

        private void Launch(IngestionJobInfo job, Plan plan, string? checkpoint)
        {
            var token = _lifetime.ApplicationStopping;
            var task = Task.Run(() => RunSafelyAsync(job, plan, checkpoint, token));
            _runs[job.JobId] = task;
            _ = task.ContinueWith(finished => _runs.TryRemove(job.JobId, out Task? removed), TaskScheduler.Default);
        }

        // ------------------------------------------------------------------ plan from approved mappings

        private async Task<Plan> BuildPlanAsync(Guid organizationId, Guid dataSourceId, string? schemaName, string? tableName, CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var source = await db.DataSourceConfigs
                .FirstOrDefaultAsync(d => d.Id == dataSourceId && d.OrganizationId == organizationId, ct)
                ?? throw new KeyNotFoundException("Data source not found.");
            if (!source.IsActive) throw new InvalidOperationException("This data source is switched off.");

            var mappings = await db.SchemaFieldMappings
                .Where(m => m.DataSourceId == dataSourceId && m.OrganizationId == organizationId && m.IsActive)
                .ToListAsync(ct);

            var personal = mappings.Where(m => m.CanonicalField == PersonalDataField.Email
                                               || m.CanonicalField == PersonalDataField.Phone
                                               || m.CanonicalField == PersonalDataField.PersonName).ToList();
            if (personal.Count == 0)
                throw new InvalidOperationException("This data source has no mapped name, e-mail or phone column yet. Finish the column mapping first.");

            var tables = personal.Select(m => (m.SchemaName, m.TableName)).Distinct().ToList();
            (string Schema, string Table) chosen;
            if (!string.IsNullOrWhiteSpace(tableName))
            {
                var wantedSchema = string.IsNullOrWhiteSpace(schemaName) ? null : schemaName;
                var match = tables.Where(t => string.Equals(t.TableName, tableName, StringComparison.OrdinalIgnoreCase)
                                              && (wantedSchema == null || string.Equals(t.SchemaName, wantedSchema, StringComparison.OrdinalIgnoreCase))).ToList();
                if (match.Count != 1)
                    throw new InvalidOperationException("The table is not one of the mapped personal-data tables of this source.");
                chosen = (match[0].SchemaName, match[0].TableName);
            }
            else if (tables.Count == 1)
            {
                chosen = (tables[0].SchemaName, tables[0].TableName);
            }
            else
            {
                throw new InvalidOperationException("This source maps several personal-data tables. Tell Kavach which one holds the people (schemaName + tableName).");
            }

            var inTable = personal.Where(m => m.SchemaName == chosen.Schema && m.TableName == chosen.Table).ToList();
            var key = mappings.Where(m => m.SchemaName == chosen.Schema && m.TableName == chosen.Table && !string.IsNullOrWhiteSpace(m.LookupKeyColumn))
                .Select(m => m.LookupKeyColumn).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("The table has no confirmed lookup key column, so it cannot be read page by page.");

            string? Column(PersonalDataField field) => inTable.Where(m => m.CanonicalField == field).Select(m => m.ColumnName).FirstOrDefault();

            return new Plan(source.DbType, source.SourceName, chosen.Schema, chosen.Table, key!,
                Column(PersonalDataField.PersonName), Column(PersonalDataField.Email), Column(PersonalDataField.Phone),
                mappings.Where(m => m.SchemaName == chosen.Schema && m.TableName == chosen.Table && m.CanonicalField == PersonalDataField.DateOfBirth)
                    .Select(m => m.ColumnName).FirstOrDefault());
        }

        // ------------------------------------------------------------------ the read loop

        private async Task RunSafelyAsync(IngestionJobInfo job, Plan plan, string? checkpoint, CancellationToken ct)
        {
            try
            {
                await RunAsync(job, plan, checkpoint, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger.LogInformation("Direct DB ingestion job {JobId} paused for shutdown; it resumes on the next start.", job.JobId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Direct DB ingestion job {JobId} failed.", job.JobId);
                try { await _jobs.FailJobAsync(job.JobId, ex.Message, CancellationToken.None); }
                catch (Exception inner) { _logger.LogError(inner, "Could not mark ingestion job {JobId} as failed.", job.JobId); }
            }
        }

        private async Task RunAsync(IngestionJobInfo job, Plan plan, string? checkpoint, CancellationToken ct)
        {
            ResolvedSourceConnection resolved;
            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var source = await db.DataSourceConfigs
                    .FirstOrDefaultAsync(d => d.Id == job.DataSourceId && d.OrganizationId == job.OrganizationId, ct)
                    ?? throw new InvalidOperationException("The data source no longer exists.");
                resolved = await _resolver.ResolveDiscoveryAsync(source, "Direct DB ingestion", ct);
            }

            DbProviderFactory factory = plan.DbType switch
            {
                DataSourceDbType.SqlServer => SqlClientFactory.Instance,
                DataSourceDbType.MySql => MySqlConnectorFactory.Instance,
                DataSourceDbType.PostgreSql => NpgsqlFactory.Instance,
                _ => throw new InvalidOperationException("This database engine cannot be ingested directly.")
            };

            await using var conn = factory.CreateConnection() ?? throw new InvalidOperationException("Could not create a database connection.");
            conn.ConnectionString = resolved.ConnectionString;

            var chunkSize = Math.Max(1, _runtime.Options.ChunkSize);
            object? lastKey = string.IsNullOrEmpty(checkpoint) ? null : KeyCodec.Decode(checkpoint);

            try
            {
                await conn.OpenAsync(ct);

                while (true)
                {
                    var page = await ReadPageWithRetryAsync(conn, plan, lastKey, chunkSize, ct);

                    if (page.Count > 0)
                    {
                        lastKey = page[^1].Key;
                        var chunk = new IngestionChunk
                        {
                            JobId = job.JobId,
                            ChunkId = Guid.NewGuid(),
                            OrganizationId = job.OrganizationId,
                            OrgUnitId = job.OrgUnitId,
                            Rows = page.Select(p => p.Row).ToList(),
                            Checkpoint = KeyCodec.Encode(lastKey)
                        };

                        await _pipeline.EnqueueChunkAsync(chunk, ct);
                        // Do not read the next page until this one is durable (this is what makes the checkpoint safe).
                        await chunk.PersistedTask.WaitAsync(TimeSpan.FromMinutes(5), ct);
                    }

                    if (page.Count < chunkSize) break;
                }
            }
            catch (DbException ex)
            {
                throw new InvalidOperationException(resolved.Connector.DescribeFailure(ex) + " [" + ex.Message + "]", ex);
            }

            await _jobs.MarkAllChunksReceivedAsync(job.JobId, ct);
            await _jobs.TryCompleteAsync(job.JobId, ct);
        }

        private async Task<List<(object Key, IngestionRow Row)>> ReadPageWithRetryAsync(
            DbConnection conn, Plan plan, object? lastKey, int size, CancellationToken ct)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await ReadPageAsync(conn, plan, lastKey, size, ct);
                }
                catch (DbException ex) when (attempt < 3)
                {
                    _logger.LogWarning(ex, "Reading a page from the source failed (attempt {Attempt}). Retrying.", attempt);
                    await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
                }
            }
        }

        private static async Task<List<(object Key, IngestionRow Row)>> ReadPageAsync(
            DbConnection conn, Plan plan, object? lastKey, int size, CancellationToken ct)
        {
            var fields = new List<string> { "name", "email", "phone", "dob" };
            var columns = new List<string?> { plan.NameColumn, plan.EmailColumn, plan.PhoneColumn, plan.DobColumn };

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = BuildSql(plan, columns, lastKey != null);
            cmd.CommandTimeout = 120;
            AddParameter(cmd, "@n", size);
            if (lastKey != null) AddParameter(cmd, "@last", lastKey);

            var page = new List<(object Key, IngestionRow Row)>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var key = reader.GetValue(0);
                if (key == DBNull.Value) continue;

                var row = new IngestionRow { ExternalReferenceId = KeyCodec.ToText(key) };
                var ordinal = 1;
                for (var i = 0; i < fields.Count; i++)
                {
                    if (columns[i] == null) continue;
                    var value = reader.GetValue(ordinal++);
                    var text = value == DBNull.Value ? null : KeyCodec.ToText(value);
                    switch (fields[i])
                    {
                        case "name": row.FullName = text; break;
                        case "email": row.Email = text; break;
                        case "phone": row.PhoneNumber = text; break;
                        case "dob": row.DateOfBirth = text; break;
                    }
                }
                page.Add((key, row));
            }
            return page;
        }

        private static string BuildSql(Plan plan, List<string?> optionalColumns, bool afterKey)
        {
            var select = new List<string> { Quote(plan.DbType, plan.KeyColumn) };
            select.AddRange(optionalColumns.Where(c => c != null).Select(c => Quote(plan.DbType, c!)));

            var from = $"{Quote(plan.DbType, plan.Schema)}.{Quote(plan.DbType, plan.Table)}";
            var key = Quote(plan.DbType, plan.KeyColumn);
            var where = afterKey ? $"WHERE {key} > @last" : $"WHERE {key} IS NOT NULL";

            return plan.DbType == DataSourceDbType.SqlServer
                ? $"SELECT TOP (@n) {string.Join(", ", select)} FROM {from} {where} ORDER BY {key};"
                : $"SELECT {string.Join(", ", select)} FROM {from} {where} ORDER BY {key} LIMIT @n;";
        }

        // Names come from this source's own approved metadata; they are still quoted as identifiers.
        private static string Quote(DataSourceDbType dbType, string identifier) => dbType switch
        {
            DataSourceDbType.MySql => "`" + identifier.Replace("`", "``") + "`",
            DataSourceDbType.PostgreSql => "\"" + identifier.Replace("\"", "\"\"") + "\"",
            _ => "[" + identifier.Replace("]", "]]") + "]"
        };

        private static void AddParameter(DbCommand cmd, string name, object value)
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            cmd.Parameters.Add(parameter);
        }
    }

    /// <summary>Saves a keyset position as text and gives it back with its original .NET type.</summary>
    internal static class KeyCodec
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Encode(object key) => key switch
        {
            long l => "L:" + l.ToString(Inv),
            int i => "L:" + i.ToString(Inv),
            short s => "L:" + s.ToString(Inv),
            byte b => "L:" + b.ToString(Inv),
            decimal d => "M:" + d.ToString(Inv),
            Guid g => "G:" + g.ToString("D"),
            DateTime dt => "D:" + dt.ToString("O", Inv),
            string str => "S:" + str,
            _ => "S:" + (Convert.ToString(key, Inv) ?? string.Empty)
        };

        public static object Decode(string text)
        {
            var value = text.Length > 2 ? text.Substring(2) : string.Empty;
            return text[0] switch
            {
                'L' => long.Parse(value, Inv),
                'M' => decimal.Parse(value, Inv),
                'G' => Guid.Parse(value),
                'D' => DateTime.Parse(value, Inv, DateTimeStyles.RoundtripKind),
                _ => value
            };
        }

        public static string ToText(object value) => value switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", Inv),
            _ => Convert.ToString(value, Inv) ?? string.Empty
        };
    }
}
