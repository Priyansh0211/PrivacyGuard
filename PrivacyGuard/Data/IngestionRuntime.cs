using PrivacyGuard.Helpers;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace PrivacyGuard.Data
{
    /// <summary>Connection strings + "is the pipeline usable" flag, shared by every ingestion component.</summary>
    public sealed class IngestionRuntime
    {
        private volatile bool _ready;
        private volatile string? _reason = "Ingestion has not started yet.";

        public IngestionOptions Options { get; }
        public string MainConnectionString { get; }
        public string StagingConnectionString { get; }

        public bool Ready => _ready;
        public string? NotReadyReason => _reason;

        public IngestionRuntime(IConfiguration configuration, IOptions<IngestionOptions> options)
        {
            Options = options.Value;
            MainConnectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing.");

            if (string.IsNullOrWhiteSpace(Options.StagingConnectionString))
            {
                var builder = new SqlConnectionStringBuilder(MainConnectionString)
                {
                    InitialCatalog = Options.StagingDatabaseName
                };
                StagingConnectionString = builder.ConnectionString;
            }
            else
            {
                StagingConnectionString = Options.StagingConnectionString!;
            }
        }

        public void MarkReady()
        {
            _reason = null;
            _ready = true;
        }

        public void MarkNotReady(string reason)
        {
            _reason = reason;
            _ready = false;
        }

        public void EnsureReady()
        {
            if (!_ready) throw new IngestionNotReadyException(_reason ?? "Ingestion is not ready.");
        }

        public async Task<SqlConnection> OpenStagingAsync(CancellationToken cancellationToken)
        {
            var connection = new SqlConnection(StagingConnectionString);
            try
            {
                await connection.OpenAsync(cancellationToken);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }

        public async Task<SqlConnection> OpenMainAsync(CancellationToken cancellationToken)
        {
            var connection = new SqlConnection(MainConnectionString);
            try
            {
                await connection.OpenAsync(cancellationToken);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }
    }
}
