using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>One person as sent by a source. Everything is text here; the reader validates it.</summary>
    public sealed class IngestionRow
    {
        public string? ExternalReferenceId { get; set; }
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? ConsumerNo { get; set; }
        public string? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    public sealed class IngestionJobInfo
    {
        public Guid JobId { get; set; }
        public Guid OrganizationId { get; set; }
        public Guid? OrgUnitId { get; set; }
        public string SourceSystem { get; set; } = string.Empty;
        public string Channel { get; set; } = string.Empty;
        public Guid? DataSourceId { get; set; }
        public string? SourceDetail { get; set; }
        public long TotalReceived { get; set; }
        public long TotalInserted { get; set; }
        public long TotalUpdated { get; set; }
        public long TotalFailed { get; set; }
        public bool AllChunksReceived { get; set; }
        public string? Checkpoint { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public sealed class IngestionFailureRow
    {
        public long TempId { get; set; }
        public string? ExternalReferenceId { get; set; }
        public string? MaskedEmail { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>A staged row as read back from the staging table.</summary>
    public sealed class StagedRow
    {
        public long TempId { get; set; }
        public string? ExternalReferenceId { get; set; }
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? ConsumerNo { get; set; }
        public string? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    /// <summary>A row that passed validation, already fitted to the DataPrincipals column rules.</summary>
    public sealed class CleanRow
    {
        /// <summary>The staged row this came from (to quarantine or send it to review).</summary>
        public long TempId { get; set; }

        public Guid PrincipalKey { get; set; } = Guid.NewGuid();

        /// <summary>HMAC of ExternalReferenceId for this data source (same as PrincipalIdentityMap). Null without a data source.</summary>
        public string? KeyHash { get; set; }

        /// <summary>ExternalReferenceId encrypted for PrincipalIdentityMap. Null without a data source.</summary>
        public string? EncryptedKey { get; set; }

        public string? ExternalReferenceId { get; set; }
        public string? Email { get; set; }
        public string? FullName { get; set; }

        /// <summary>First word of FullName, lower case, dots removed ("Rohan S." -> "rohan"). Used to tell siblings apart.</summary>
        public string? FirstName { get; set; }

        public string? Mobile { get; set; }
        public string? ConsumerNo { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Class { get; set; }
        public string? PreferredLocale { get; set; }
    }

    public sealed class StartDirectDbIngestionDto
    {
        public Guid DataSourceId { get; set; }
        public string? SchemaName { get; set; }
        public string? TableName { get; set; }
        public Guid? OrgUnitId { get; set; }
    }

    public sealed class CreateProviderCredentialDto
    {
        /// <summary>The API Bridge data source this key sends people for.</summary>
        public Guid DataSourceId { get; set; }

        public string Name { get; set; } = string.Empty;
        public Guid? OrgUnitId { get; set; }
        public int? ExpiresInDays { get; set; }
    }

    /// <summary>Signed batch pushed by an external system to the ingestion webhook.</summary>
    public sealed class WebhookBatchRequest
    {
        /// <summary>Empty on the first batch of a load: Kavach opens a job and returns its id. Send that id on the next batches.</summary>
        public Guid? JobId { get; set; }

        /// <summary>Your own id for this batch. Sending the same id again is safe (no duplicate rows, no double count).</summary>
        public Guid? BatchId { get; set; }

        public string? SourceSystem { get; set; }

        /// <summary>true on the last batch of the load; the job then finishes once everything is merged.</summary>
        public bool IsFinalBatch { get; set; }

        public List<IngestionRow>? Records { get; set; }
    }

    /// <summary>An active provider credential and its decrypted signing secret (never leaves the server).</summary>
    public sealed record ResolvedProvider(ProviderCredential Credential, byte[] SecretBytes);

    /// <summary>A staged chunk that one reader has claimed for processing.</summary>
    public sealed record IngestionChunkClaim(Guid ChunkId, Guid JobId, Guid OrganizationId, Guid? OrgUnitId, int Attempts);

    /// <summary>What one merge did. Review rows were not loaded: a person must link them by hand.</summary>
    public sealed record IngestionMergeResult(int Inserted, int Updated, int Linked, List<(long TempId, string Reason)> Review);

    public sealed record IngestionStatusResponse(bool Ready, string? Reason, int BufferedChunks, int ChunkSize, int ChannelCapacity);

    public sealed record IngestionFailuresResponse(Guid JobId, long TotalFailed, List<IngestionFailureRow> Rows);

    public sealed record ProviderCredentialResponse(
        Guid Id, string Name, string ProviderKey, Guid DataSourceId, string? DataSourceName, Guid? OrgUnitId, bool IsActive,
        DateTime? ExpiresAtUtc, DateTime CreatedAtUtc, DateTime? LastUsedAtUtc);

    public sealed record ProviderCredentialCreatedResponse(
        Guid Id, string Name, string ProviderKey, Guid DataSourceId, string SigningSecret, DateTime? ExpiresAtUtc, string Note);

    /// <summary>What the webhook answers: HTTP status, JSON body, and an optional Retry-After in seconds.</summary>
    public sealed record WebhookBatchResult(int StatusCode, object Body, int? RetryAfterSeconds = null);

    public sealed record WebhookBatchAccepted(bool Success, string Status, Guid JobId, List<Guid> ChunkIds, int Received);
}
