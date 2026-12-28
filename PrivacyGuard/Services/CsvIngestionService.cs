using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// CSV upload as a third ingestion channel. Rows go through the RAM channel into staging, and the staging reader
    /// merges them with the same rules as Direct DB and Webhook: match by the source's key, then by e-mail/mobile with
    /// first-name agreement, siblings kept apart, unclear rows sent to review. Nothing here writes DataPrincipals directly.
    /// </summary>
    public sealed class CsvIngestionService : ICsvIngestionService
    {
        public const int MaxRows = 200_000;
        private const int MaxProblemsShown = 100;

        private readonly IChunkIngestionPipeline _pipeline;
        private readonly IIngestionJobService _jobs;
        private readonly IDataSourceRepository _dataSources;
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<CsvIngestionService> _logger;

        public CsvIngestionService(
            IChunkIngestionPipeline pipeline,
            IIngestionJobService jobs,
            IDataSourceRepository dataSources,
            IngestionRuntime runtime,
            ILogger<CsvIngestionService> logger)
        {
            _pipeline = pipeline;
            _jobs = jobs;
            _dataSources = dataSources;
            _runtime = runtime;
            _logger = logger;
        }

        public Task<CsvPreviewResponse> PreviewAsync(Guid organizationId, string fileName, Stream file, string? keyColumn,
            CancellationToken cancellationToken)
        {
            using var reader = new CsvIngestionReader(file, keyColumn);
            int total = 0, valid = 0, withKey = 0, duplicates = 0;
            var problems = new List<CsvRowProblem>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IngestionRow? row;
            while ((row = reader.Next()) != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++total > MaxRows)
                    throw new InvalidDataException($"The file has more than {MaxRows:N0} rows. Split it into smaller files.");

                // The same check the staging reader runs, so the preview tells the truth.
                if (IngestionRowValidator.TryClean(ToStaged(row), out var clean, out var error))
                {
                    valid++;
                    if (clean!.ExternalReferenceId != null)
                    {
                        withKey++;
                        if (!seenKeys.Add(clean.ExternalReferenceId)) duplicates++;
                    }
                }
                else if (problems.Count < MaxProblemsShown)
                    problems.Add(new CsvRowProblem(reader.RowNumber, error ?? "Invalid row."));
            }

            var warnings = Warnings(reader, total, withKey, duplicates);
            return Task.FromResult(new CsvPreviewResponse(
                fileName, total, valid, total - valid, withKey, duplicates, withKey > 0,
                reader.Columns, reader.UnusedColumns, warnings, problems));
        }

        public async Task<CsvIngestionStarted> StartAsync(Guid organizationId, Guid? orgUnitId, Guid? dataSourceId, string fileName,
            Stream file, string? keyColumn, CancellationToken cancellationToken)
        {
            _runtime.EnsureReady();

            string? sourceName = null;
            if (dataSourceId.HasValue)
            {
                var source = await _dataSources.FindActiveAsync(dataSourceId.Value, organizationId, tracking: false, cancellationToken)
                             ?? throw new InvalidOperationException("The selected data source does not exist or is not active.");
                sourceName = source.SourceName;
            }

            using var reader = new CsvIngestionReader(file, keyColumn);

            // Keys are remembered per data source. Without one, a key cannot be stored, and the next upload of the
            // same file would add these people again: so a file with a key column needs its data source.
            if (reader.Columns.ExternalReferenceId != null && !dataSourceId.HasValue)
                throw new InvalidOperationException(
                    $"The file has a key column (\"{reader.Columns.ExternalReferenceId}\"). Choose the system it was exported from, so the same people are updated next time instead of added again.");

            var label = Shorten(string.IsNullOrWhiteSpace(sourceName) ? $"CSV {fileName}" : $"{sourceName} (CSV)", 100);
            var jobId = await _jobs.CreateJobAsync(organizationId, orgUnitId, label, IngestionChannels.CsvUpload, dataSourceId,
                Shorten($"File: {fileName}", 300), cancellationToken);

            var chunkSize = Math.Max(1, _runtime.Options.ChunkSize);
            var pending = new List<IngestionChunk>();
            var buffer = new List<IngestionRow>(chunkSize);
            var sent = 0;

            try
            {
                async Task FlushAsync()
                {
                    if (buffer.Count == 0) return;
                    var chunk = new IngestionChunk
                    {
                        JobId = jobId,
                        ChunkId = Guid.NewGuid(),
                        OrganizationId = organizationId,
                        OrgUnitId = orgUnitId,
                        Rows = buffer
                    };
                    await _pipeline.EnqueueChunkAsync(chunk, cancellationToken);
                    pending.Add(chunk);
                    sent += buffer.Count;
                    buffer = new List<IngestionRow>(chunkSize);
                }

                IngestionRow? row;
                while ((row = reader.Next()) != null)
                {
                    if (sent + buffer.Count >= MaxRows)
                        throw new InvalidDataException($"The file has more than {MaxRows:N0} rows. Split it into smaller files.");
                    buffer.Add(row);
                    if (buffer.Count >= chunkSize) await FlushAsync();
                }
                await FlushAsync();

                if (sent == 0)
                    throw new InvalidDataException("The file has a header but no data rows.");

                // Answer only when every row is safely in the staging database.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(_runtime.Options.PersistTimeoutSeconds * Math.Max(1, pending.Count)));
                await Task.WhenAll(pending.Select(c => c.PersistedTask)).WaitAsync(timeout.Token);

                await _jobs.MarkAllChunksReceivedAsync(jobId, cancellationToken);
                await _jobs.TryCompleteAsync(jobId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                try { await _jobs.FailJobAsync(jobId, "CSV upload stopped: " + Shorten(ex.Message, 200), CancellationToken.None); }
                catch (Exception inner) { _logger.LogError(inner, "Could not close CSV ingestion job {JobId}.", jobId); }
                if (ex is OperationCanceledException)
                    throw new IngestionNotReadyException("The server is busy. Upload the file again in a minute.");
                throw;
            }

            var note = reader.IgnoredClassValues > 0
                ? $"{reader.IgnoredClassValues} values in the \"{reader.Columns.Class}\" column were not adult/child/person_with_disability and were left out."
                : "Rows are being matched and loaded. Open the job to see the result and any rows that need review.";
            return new CsvIngestionStarted(jobId, sent, note);
        }

        private static List<string> Warnings(CsvIngestionReader reader, int total, int withKey, int duplicates)
        {
            var list = new List<string>();
            if (total == 0) list.Add("The file has a header but no data rows.");
            if (reader.Columns.Email == null && reader.Columns.ExternalReferenceId == null)
                list.Add("No e-mail column and no key column was found. Every row needs one of them.");
            if (reader.Columns.ExternalReferenceId == null)
                list.Add("No key column (enrollment no, student id, employee id ...) was found. People will be matched by e-mail and mobile only. If the file has one, enter its header as the key column.");
            if (withKey > 0)
                list.Add("This file has keys: choose the system it was exported from before loading.");
            if (duplicates > 0)
                list.Add($"{duplicates} keys appear more than once. Rows with the same key become one person; where both rows have a value, the later row's value is used.");
            if (reader.IgnoredClassValues > 0)
                list.Add($"{reader.IgnoredClassValues} values in the \"{reader.Columns.Class}\" column are not adult/child/person_with_disability. They will be left out (people are loaded as adult). Name the column \"PrincipalClass\" if it is the DPDP class.");
            return list;
        }

        private static StagedRow ToStaged(IngestionRow r) => new()
        {
            ExternalReferenceId = r.ExternalReferenceId,
            FullName = r.FullName,
            Email = r.Email,
            PhoneNumber = r.PhoneNumber,
            ConsumerNo = r.ConsumerNo,
            DateOfBirth = r.DateOfBirth,
            Class = r.Class,
            PreferredLocale = r.PreferredLocale
        };

        private static string Shorten(string value, int max) => value.Length <= max ? value : value.Substring(0, max - 3) + "...";
    }
}
