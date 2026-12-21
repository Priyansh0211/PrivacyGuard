-- PrivacyGuard / Kavach: temporary staging database for high-volume ingestion.
-- The app creates all of this by itself at start-up (Ingestion:AutoCreateStagingDatabase = true).
-- Run this script by hand only when the app login has no CREATE DATABASE right.
-- Run it on the SAME SQL Server as the main database.

IF DB_ID(N'PrivacyGuard_Staging') IS NULL CREATE DATABASE PrivacyGuard_Staging;
GO
ALTER DATABASE PrivacyGuard_Staging SET RECOVERY SIMPLE;
GO
USE PrivacyGuard_Staging;
GO

IF OBJECT_ID(N'dbo.IngestionJobs', N'U') IS NULL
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
);
GO

IF OBJECT_ID(N'dbo.IngestionChunks', N'U') IS NULL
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
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IngestionChunks_Status_Created' AND object_id = OBJECT_ID(N'dbo.IngestionChunks'))
CREATE NONCLUSTERED INDEX IX_IngestionChunks_Status_Created ON dbo.IngestionChunks (Status, CreatedAtUtc);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IngestionChunks_JobId' AND object_id = OBJECT_ID(N'dbo.IngestionChunks'))
CREATE NONCLUSTERED INDEX IX_IngestionChunks_JobId ON dbo.IngestionChunks (JobId);
GO

IF OBJECT_ID(N'dbo.TempDataPrincipals', N'U') IS NULL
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
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TempDataPrincipals_ChunkId_Status' AND object_id = OBJECT_ID(N'dbo.TempDataPrincipals'))
CREATE NONCLUSTERED INDEX IX_TempDataPrincipals_ChunkId_Status ON dbo.TempDataPrincipals (ChunkId, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TempDataPrincipals_JobId_Status' AND object_id = OBJECT_ID(N'dbo.TempDataPrincipals'))
CREATE NONCLUSTERED INDEX IX_TempDataPrincipals_JobId_Status ON dbo.TempDataPrincipals (JobId, Status);
GO
