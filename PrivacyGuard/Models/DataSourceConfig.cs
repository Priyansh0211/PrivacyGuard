using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.Models
{
    public class DataSourceConfig
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid OrganizationId { get; set; }

        public Guid? OrgUnitId { get; set; }

        [Required, MaxLength(120)]
        public string SourceName { get; set; } = string.Empty;

        public DataSourceDbType DbType { get; set; } = DataSourceDbType.SqlServer;

        [MaxLength(40)]
        public string ConnectionMode { get; set; } = "DirectTls";

        public string? EncryptedDiscoveryConnStr { get; set; }

        /// <summary>
        /// Old write login. Kavach no longer writes to organisation databases: this is never used, and
        /// DataSeeder.RemoveWriteLogins empties it at startup. The column can be dropped in a later migration.
        /// </summary>
        public string? EncryptedExecutionConnStr { get; set; }

        // ---- Direct DB target (non-secret, shown in the UI). Passwords live only inside the
        // encrypted connection strings above and are never returned by the API.
        [MaxLength(255)]
        public string? Host { get; set; }

        public int? Port { get; set; }

        [MaxLength(128)]
        public string? DatabaseName { get; set; }

        [MaxLength(128)]
        public string? DiscoveryUsername { get; set; }

        /// <summary>Old write login's user name: never used, emptied at startup (see EncryptedExecutionConnStr).</summary>
        [MaxLength(128)]
        public string? ExecutionUsername { get; set; }

        /// <summary>TLS is always required; this only skips certificate-chain validation (self-signed servers).</summary>
        public bool TrustServerCertificate { get; set; } = false;

        /// <summary>API Bridge: HTTPS address of the source system that takes erasure and DSAR requests.</summary>
        [MaxLength(500)]
        public string? ApiBridgeEndpointUrl { get; set; }

        /// <summary>API Bridge: secret Kavach signs its requests with (encrypted). The source uses it to check them.</summary>
        public string? EncryptedApiBridgeSecret { get; set; }

        [MaxLength(100)]
        public string? ServerVersion { get; set; }

        /// <summary>Result of the last test: true means the discovery login can change data (should be read-only).</summary>
        public bool? DiscoveryLoginCanWrite { get; set; }

        /// <summary>When the table inventory (Step 2) was last scanned.</summary>
        public DateTime? LastInventoryScanAtUtc { get; set; }

        // ---- Step 5: scheduled re-scan ----
        /// <summary>True stops the background worker for this source. (Stored as "paused" so existing rows keep syncing.)</summary>
        public bool SyncPaused { get; set; }

        /// <summary>Hours between scheduled syncs; null means the SchemaSync:DefaultIntervalHours setting.</summary>
        public int? SyncIntervalHours { get; set; }

        public DateTime? LastSyncAttemptAtUtc { get; set; }

        /// <summary>"Succeeded" or "Failed"; null until the first sync.</summary>
        [MaxLength(40)]
        public string? LastSyncStatus { get; set; }

        public int ConsecutiveSyncFailures { get; set; }

        /// <summary>Which worker or request is syncing this source right now (one at a time, across servers).</summary>
        [MaxLength(100)]
        public string? SyncLeaseOwner { get; set; }

        public DateTime? SyncLeaseUntilUtc { get; set; }

        [MaxLength(40)]
        public string LastHealthStatus { get; set; } = "Unknown";

        public DateTime? LastCheckedAtUtc { get; set; }

        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public ICollection<SchemaFieldMapping> FieldMappings { get; set; } = new List<SchemaFieldMapping>();
        public ICollection<PrincipalIdentityMap> IdentityMaps { get; set; } = new List<PrincipalIdentityMap>();
    }
}