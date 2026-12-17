using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// Prepares everything the pipeline needs and flips <see cref="IngestionRuntime.Ready"/>.
    /// Keeps retrying (the DBA may apply the EF migration after the app started) and never stops the host from starting.
    /// </summary>
    public sealed class IngestionBootstrapService : BackgroundService
    {
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<IngestionBootstrapService> _logger;

        public IngestionBootstrapService(IngestionRuntime runtime, ILogger<IngestionBootstrapService> logger)
        {
            _runtime = runtime;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_runtime.Options.Enabled)
            {
                _runtime.MarkNotReady("Ingestion is switched off (Ingestion:Enabled = false).");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PrepareAsync(stoppingToken);
                    _runtime.MarkReady();
                    _logger.LogInformation("Ingestion pipeline is ready (staging database prepared, main database checked).");
                    return;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _runtime.MarkNotReady(ex.Message);
                    _logger.LogError(ex, "Ingestion is not ready yet: {Reason}. Retrying in 30 seconds.", ex.Message);
                }

                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }

        private async Task PrepareAsync(CancellationToken ct)
        {
            await EnsureStagingDatabaseAsync(ct);

            await using (var staging = await _runtime.OpenStagingAsync(ct))
            {
                foreach (var statement in StagingSchema.Statements)
                {
                    await using var cmd = new SqlCommand(statement, staging);
                    await cmd.ExecuteNonQueryAsync(ct);
                }

                // Crash recovery: chunks that were being processed when the server stopped go back to Pending.
                // The merge is idempotent, so processing such a chunk again creates no duplicates.
                if (_runtime.Options.ResetProcessingOnStartup)
                {
                    await using var reset = new SqlCommand("UPDATE dbo.IngestionChunks SET Status = 0 WHERE Status = 1;", staging);
                    var n = await reset.ExecuteNonQueryAsync(ct);
                    if (n > 0) _logger.LogWarning("Crash recovery: {Count} chunk(s) put back to Pending.", n);
                }
            }

            await using var main = await _runtime.OpenMainAsync(ct);

            await using (var readiness = new SqlCommand(StagingSchema.MainReadinessSql, main))
            {
                var ok = Convert.ToInt32(await readiness.ExecuteScalarAsync(ct));
                if (ok != 1)
                    throw new InvalidOperationException(
                        "The main database is not prepared for ingestion. Apply the EF migration (dotnet ef database update) " +
                        "that adds DataPrincipals.ExternalReferenceId, ProviderCredentials and IngestionJobRecords.");
            }

            await using var sequence = new SqlCommand(StagingSchema.MainSequenceSql, main);
            await sequence.ExecuteNonQueryAsync(ct);
        }

        private async Task EnsureStagingDatabaseAsync(CancellationToken ct)
        {
            try
            {
                await using var probe = await _runtime.OpenStagingAsync(ct);
                await using var recovery = new SqlCommand(
                    "IF EXISTS (SELECT 1 FROM sys.databases WHERE name = DB_NAME() AND recovery_model_desc <> 'SIMPLE') " +
                    "EXEC(N'ALTER DATABASE ' + QUOTENAME(DB_NAME()) + N' SET RECOVERY SIMPLE');", probe);
                try { await recovery.ExecuteNonQueryAsync(ct); }
                catch (SqlException ex) { _logger.LogWarning("Could not set RECOVERY SIMPLE on the staging database: {Message}", ex.Message); }
                return;
            }
            catch (SqlException) when (_runtime.Options.AutoCreateStagingDatabase)
            {
                // Database missing (or login failed): try to create it below.
            }

            var target = new SqlConnectionStringBuilder(_runtime.StagingConnectionString);
            var databaseName = target.InitialCatalog;
            if (!Regex.IsMatch(databaseName, "^[A-Za-z0-9_]{1,100}$"))
                throw new InvalidOperationException("Staging database name may contain only letters, digits and underscore.");

            target.InitialCatalog = "master";
            await using var master = new SqlConnection(target.ConnectionString);
            await master.OpenAsync(ct);
            await using var create = new SqlCommand(
                @"IF DB_ID(@n) IS NULL
                  BEGIN
                      DECLARE @create NVARCHAR(300) = N'CREATE DATABASE ' + QUOTENAME(@n);
                      EXEC (@create);
                  END
                  DECLARE @alter NVARCHAR(300) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET RECOVERY SIMPLE';
                  EXEC (@alter);", master);
            create.Parameters.AddWithValue("@n", databaseName);
            await create.ExecuteNonQueryAsync(ct);
            _logger.LogInformation("Staging database {Database} created with RECOVERY SIMPLE.", databaseName);
        }
    }
}
