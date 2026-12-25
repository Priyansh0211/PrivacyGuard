using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Repositories;

namespace PrivacyGuard.Repositories
{
    public sealed class IngestionSchemaRepository : IIngestionSchemaRepository
    {
        private readonly IngestionRuntime _runtime;
        private readonly ILogger<IngestionSchemaRepository> _logger;

        public IngestionSchemaRepository(IngestionRuntime runtime, ILogger<IngestionSchemaRepository> logger)
        {
            _runtime = runtime;
            _logger = logger;
        }

        public async Task EnsureStagingDatabaseAsync(CancellationToken ct)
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
        public async Task ApplyStagingSchemaAsync(CancellationToken ct)
        {
            await using var staging = await _runtime.OpenStagingAsync(ct);
            foreach (var statement in IngestionStagingSchema.Statements)
            {
                await using var cmd = new SqlCommand(statement, staging);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        public async Task<int> ResetProcessingChunksAsync(CancellationToken ct)
        {
            await using var staging = await _runtime.OpenStagingAsync(ct);
            await using var reset = new SqlCommand("UPDATE dbo.IngestionChunks SET Status = 0 WHERE Status = 1;", staging);
            return await reset.ExecuteNonQueryAsync(ct);
        }

        public async Task<bool> IsMainDatabaseReadyAsync(CancellationToken ct)
        {
            await using var main = await _runtime.OpenMainAsync(ct);
            await using var readiness = new SqlCommand(IngestionStagingSchema.MainReadinessSql, main);
            return Convert.ToInt32(await readiness.ExecuteScalarAsync(ct)) == 1;
        }

        public async Task EnsureMainSequenceAsync(CancellationToken ct)
        {
            await using var main = await _runtime.OpenMainAsync(ct);
            await using var sequence = new SqlCommand(IngestionStagingSchema.MainSequenceSql, main);
            await sequence.ExecuteNonQueryAsync(ct);
        }
    }
}
