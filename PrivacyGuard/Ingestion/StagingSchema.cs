namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// DDL of the temporary staging database. Every statement is idempotent and runs as its own batch.
    /// Text columns are wider than the main table on purpose: an over-long value must reach the reader and be
    /// quarantined (Status = 2) instead of failing the whole 5,000-row bulk copy.
    /// </summary>
    public static class StagingSchema
    {
        public static readonly string[] Statements =
        {
@"IF OBJECT_ID(N'dbo.IngestionJobs', N'U') IS NULL
CREATE TABLE dbo.IngestionJobs (
    JobId             UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    OrganizationId    UNIQUEIDENTIFIER NOT NULL,
    OrgUnitId         UNIQUEIDENTIFIER NULL,
    SourceSystem      NVARCHAR(100)    NOT NULL,
    Channel           NVARCHAR(30)     NOT NULL,
    DataSourceId      UNIQUEIDENTIFIER NULL,
    SourceDetail      NVARCHAR(300)    NULL,
    TotalReceived     BIGINT NOT NULL DEFAULT 0,
    TotalInserted     BIGINT NOT NULL DEFAULT 0,
    TotalUpdated      BIGINT NOT NULL DEFAULT 0,
    TotalFailed       BIGINT NOT NULL DEFAULT 0,
    AllChunksReceived BIT NOT NULL DEFAULT 0,
    [Checkpoint]        NVARCHAR(400) NULL,
    Status            NVARCHAR(30) NOT NULL DEFAULT 'Running',
    ErrorMessage      NVARCHAR(500) NULL,
    CreatedAtUtc      DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CompletedAtUtc    DATETIME2 NULL
);",
@"IF OBJECT_ID(N'dbo.IngestionChunks', N'U') IS NULL
CREATE TABLE dbo.IngestionChunks (
    ChunkId        UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    JobId          UNIQUEIDENTIFIER NOT NULL,
    OrganizationId UNIQUEIDENTIFIER NOT NULL,
    OrgUnitId      UNIQUEIDENTIFIER NULL,
    RowsInChunk    INT NOT NULL,
    Status         TINYINT NOT NULL DEFAULT 0,   -- 0=Pending, 1=Processing, 3=Dead (too many attempts)
    Attempts       INT NOT NULL DEFAULT 0,
    CreatedAtUtc   DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    ClaimedAtUtc   DATETIME2 NULL
);",
@"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IngestionChunks_Status_Created' AND object_id = OBJECT_ID(N'dbo.IngestionChunks'))
CREATE NONCLUSTERED INDEX IX_IngestionChunks_Status_Created ON dbo.IngestionChunks (Status, CreatedAtUtc);",
@"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IngestionChunks_JobId' AND object_id = OBJECT_ID(N'dbo.IngestionChunks'))
CREATE NONCLUSTERED INDEX IX_IngestionChunks_JobId ON dbo.IngestionChunks (JobId);",
@"IF OBJECT_ID(N'dbo.TempDataPrincipals', N'U') IS NULL
CREATE TABLE dbo.TempDataPrincipals (
    TempId              BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY CLUSTERED,
    JobId               UNIQUEIDENTIFIER NOT NULL,
    ChunkId             UNIQUEIDENTIFIER NOT NULL,
    OrganizationId      UNIQUEIDENTIFIER NOT NULL,
    OrgUnitId           UNIQUEIDENTIFIER NULL,
    ExternalReferenceId NVARCHAR(400) NULL,
    FullName            NVARCHAR(400) NULL,
    Email               NVARCHAR(400) NULL,
    PhoneNumber         NVARCHAR(400) NULL,
    ConsumerNo          NVARCHAR(400) NULL,
    DateOfBirth         NVARCHAR(60)  NULL,
    Class               NVARCHAR(60)  NULL,
    PreferredLocale     NVARCHAR(30)  NULL,
    Status              TINYINT NOT NULL DEFAULT 0,   -- 0=Pending, 1=Processing, 2=Failed (quarantined)
    ErrorMessage        NVARCHAR(500) NULL,
    CreatedAtUtc        DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);",
@"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TempDataPrincipals_ChunkId_Status' AND object_id = OBJECT_ID(N'dbo.TempDataPrincipals'))
CREATE NONCLUSTERED INDEX IX_TempDataPrincipals_ChunkId_Status ON dbo.TempDataPrincipals (ChunkId, Status);",
@"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TempDataPrincipals_JobId_Status' AND object_id = OBJECT_ID(N'dbo.TempDataPrincipals'))
CREATE NONCLUSTERED INDEX IX_TempDataPrincipals_JobId_Status ON dbo.TempDataPrincipals (JobId, Status);"
        };

        /// <summary>Main-database objects the merge needs (sequence for collision-free ReferenceId).</summary>
        public const string MainSequenceSql =
@"IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'DataPrincipalRefSeq' AND schema_id = SCHEMA_ID(N'dbo'))
CREATE SEQUENCE dbo.DataPrincipalRefSeq AS BIGINT START WITH 100000 INCREMENT BY 1 CACHE 1000;";

        /// <summary>1 = everything the merge needs exists in the main database.</summary>
        public const string MainReadinessSql =
@"SELECT CASE WHEN
      COL_LENGTH(N'dbo.DataPrincipals', N'ExternalReferenceId') IS NOT NULL
  AND OBJECT_ID(N'dbo.ProviderCredentials', N'U') IS NOT NULL
  AND OBJECT_ID(N'dbo.IngestionJobRecords', N'U') IS NOT NULL
  AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.DataPrincipals') AND name = N'IX_DataPrincipals_Org_ExternalRef')
  AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.DataPrincipals') AND name = N'IX_DataPrincipals_Org_Email')
THEN 1 ELSE 0 END;";
    }
}
