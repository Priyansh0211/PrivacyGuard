using System.Data.Common;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Npgsql;

namespace PrivacyGuard.OnPremAgent
{
    /// <summary>
    /// Channel 3. Runs inside the customer's firewall, reads its own database with a watermark (key &gt; last synced id),
    /// compresses each batch, signs it and pushes it to Kavach over outbound HTTPS (443). The watermark moves forward
    /// only after Kavach answered 202, and Kavach answers 202 only when the batch is durably staged.
    /// </summary>
    public sealed class AgentWorker : BackgroundService
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly string[] FieldOrder =
            { "FullName", "Email", "PhoneNumber", "ConsumerNo", "DateOfBirth", "Class", "PreferredLocale" };

        private readonly AgentOptions _options;
        private readonly IHostApplicationLifetime _lifetime;
        private readonly ILogger<AgentWorker> _logger;
        private readonly HttpClient _http;
        private readonly CheckpointStore _checkpoints;

        public AgentWorker(IOptions<AgentOptions> options, IHostApplicationLifetime lifetime, ILogger<AgentWorker> logger)
        {
            _options = options.Value;
            _lifetime = lifetime;
            _logger = logger;
            _checkpoints = new CheckpointStore(_options.CheckpointPath);
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                _options.Validate();
                _http.BaseAddress = new Uri(_options.ServerUrl);
            }
            catch (Exception ex)
            {
                _logger.LogCritical("Agent configuration problem: {Message}", ex.Message);
                _lifetime.StopApplication();
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await SyncCycleAsync(stoppingToken);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, _options.IdleSeconds)), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (FatalAgentException ex)
                {
                    _logger.LogCritical("Stopping: {Message}", ex.Message);
                    _lifetime.StopApplication();
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Sync cycle failed. Trying again in a minute.");
                    try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }

        // One load: read page after page until a page is shorter than BatchSize.
        private async Task SyncCycleAsync(CancellationToken ct)
        {
            var state = _checkpoints.Load();
            var factory = GetFactory(_options.DbProvider);

            await using var conn = factory.CreateConnection() ?? throw new FatalAgentException("Cannot create a database connection.");
            conn.ConnectionString = _options.ConnectionString;
            await conn.OpenAsync(ct);

            while (!ct.IsCancellationRequested)
            {
                var page = await ReadPageAsync(conn, state.LastSyncedId, _options.BatchSize, ct);
                if (page.Count == 0 && state.JobId == null) return; // nothing new

                var isFinal = page.Count < _options.BatchSize;
                var lastKey = page.Count > 0 ? page[^1].Key : state.LastSyncedId;
                var batchId = BatchIdFor(state.LastSyncedId, lastKey, isFinal);

                var jobId = await PushAsync(state.JobId, batchId, isFinal, page.Select(p => p.Row).ToList(), ct);

                state.LastSyncedId = lastKey;
                state.JobId = isFinal ? null : jobId;
                _checkpoints.Save(state);

                _logger.LogInformation("Batch accepted: {Count} rows, watermark now {Watermark}{Final}.",
                    page.Count, lastKey, isFinal ? " (load finished)" : string.Empty);

                if (isFinal) return;
            }
        }

        // ---------------------------------------------------------------- push with retry

        private async Task<Guid> PushAsync(Guid? jobId, Guid batchId, bool isFinal, List<Dictionary<string, string?>> records, CancellationToken ct)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                jobId,
                batchId,
                sourceSystem = _options.SourceSystem,
                isFinalBatch = isFinal,
                records
            }, Json);
            var gzip = Compress(body);
            var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_options.SigningSecret), gzip)).ToLowerInvariant();

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, _options.WebhookPath) { Content = new ByteArrayContent(gzip) };
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                    request.Content.Headers.ContentEncoding.Add("gzip");
                    request.Headers.Add("X-Provider-Key", _options.ProviderKey);
                    request.Headers.Add("X-Kavach-Signature", signature);

                    using var response = await _http.SendAsync(request, ct);
                    var text = await response.Content.ReadAsStringAsync(ct);

                    if (response.StatusCode == HttpStatusCode.Accepted)
                    {
                        using var doc = JsonDocument.Parse(text);
                        return doc.RootElement.GetProperty("jobId").GetGuid();
                    }

                    if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                        throw new FatalAgentException("Kavach rejected the provider key or signature (401/403). Check ProviderKey and SigningSecret.");
                    if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict && jobId != null)
                        throw new FatalAgentException("The Kavach job of this load no longer exists or is closed. Delete the JobId from checkpoint.json and restart.");
                    if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                        throw new FatalAgentException($"Kavach refused the batch ({(int)response.StatusCode}): {text}");

                    _logger.LogWarning("Kavach answered {Status}. Will retry (attempt {Attempt}).", (int)response.StatusCode, attempt);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    _logger.LogWarning("Network problem ({Message}). Will retry (attempt {Attempt}).", ex.Message, attempt);
                }

                var wait = Math.Min(300, Math.Pow(2, Math.Min(attempt, 8)));
                await Task.Delay(TimeSpan.FromSeconds(wait + Random.Shared.NextDouble() * 3), ct);
            }
        }

        // ---------------------------------------------------------------- read local database

        private async Task<List<(long Key, Dictionary<string, string?> Row)>> ReadPageAsync(DbConnection conn, long lastId, int size, CancellationToken ct)
        {
            var provider = _options.DbProvider;
            var columns = FieldOrder
                .Where(f => _options.Columns.TryGetValue(f, out var c) && !string.IsNullOrWhiteSpace(c))
                .ToList();

            var select = new List<string> { Quote(provider, _options.KeyColumn) };
            select.AddRange(columns.Select(f => Quote(provider, _options.Columns[f]!)));
            var from = $"{Quote(provider, _options.Schema)}.{Quote(provider, _options.Table)}";
            var key = Quote(provider, _options.KeyColumn);

            var sql = provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase)
                ? $"SELECT TOP (@n) {string.Join(", ", select)} FROM {from} WHERE {key} > @last ORDER BY {key};"
                : $"SELECT {string.Join(", ", select)} FROM {from} WHERE {key} > @last ORDER BY {key} LIMIT @n;";

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = 120;
            AddParameter(cmd, "@n", size);
            AddParameter(cmd, "@last", lastId);

            var page = new List<(long, Dictionary<string, string?>)>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var keyValue = Convert.ToInt64(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
                var row = new Dictionary<string, string?> { ["externalReferenceId"] = keyValue.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                for (var i = 0; i < columns.Count; i++)
                {
                    var value = reader.GetValue(i + 1);
                    row[ToJsonName(columns[i])] = value == DBNull.Value ? null
                        : value is DateTime dt ? dt.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
                        : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
                }
                page.Add((keyValue, row));
            }
            return page;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Same position in the same load always gives the same BatchId, so a resend after a crash is recognised by Kavach.</summary>
        private Guid BatchIdFor(long fromKey, long toKey, bool isFinal)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{_options.SourceSystem}|{_options.Table}|{fromKey}|{toKey}|{isFinal}"));
            return new Guid(hash.AsSpan(0, 16));
        }

        private static byte[] Compress(byte[] data)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(data, 0, data.Length);
            return output.ToArray();
        }

        private static string ToJsonName(string field) => char.ToLowerInvariant(field[0]) + field.Substring(1);

        private static DbProviderFactory GetFactory(string provider) => provider.ToLowerInvariant() switch
        {
            "sqlserver" => SqlClientFactory.Instance,
            "mysql" => MySqlConnectorFactory.Instance,
            "postgresql" or "postgres" => NpgsqlFactory.Instance,
            _ => throw new FatalAgentException("Agent:DbProvider must be SqlServer, MySql or PostgreSql.")
        };

        private static string Quote(string provider, string identifier) => provider.ToLowerInvariant() switch
        {
            "mysql" => "`" + identifier.Replace("`", "``") + "`",
            "postgresql" or "postgres" => "\"" + identifier.Replace("\"", "\"\"") + "\"",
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

    /// <summary>Retrying cannot fix this; a person has to look.</summary>
    public sealed class FatalAgentException : Exception
    {
        public FatalAgentException(string message) : base(message) { }
    }
}
