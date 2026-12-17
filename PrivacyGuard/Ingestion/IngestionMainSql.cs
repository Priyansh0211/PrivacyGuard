namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// The set-based upsert into the main database. Written as UPDATE + INSERT inside one transaction instead of T-SQL MERGE:
    /// MERGE cannot use NEXT VALUE FOR (collision-free ReferenceId) and has well-known concurrency bugs.
    /// The lookups use UPDLOCK + HOLDLOCK on indexed columns, so two writers cannot insert the same person twice.
    /// </summary>
    internal static class IngestionMainSql
    {
        public const string CreateIncoming =
@"CREATE TABLE #IncomingBatch (
    RowNo               INT NOT NULL PRIMARY KEY,
    PrincipalKey        UNIQUEIDENTIFIER NOT NULL,
    ExternalReferenceId NVARCHAR(100) COLLATE DATABASE_DEFAULT NULL,
    Email               NVARCHAR(100) COLLATE DATABASE_DEFAULT NULL,
    FullName            NVARCHAR(150) COLLATE DATABASE_DEFAULT NULL,
    Mobile              NVARCHAR(15)  COLLATE DATABASE_DEFAULT NULL,
    ConsumerNo          NVARCHAR(50)  COLLATE DATABASE_DEFAULT NULL,
    DateOfBirth         DATETIME2 NULL,
    Class               NVARCHAR(30)  COLLATE DATABASE_DEFAULT NULL,
    PreferredLocale     NVARCHAR(10)  COLLATE DATABASE_DEFAULT NULL,
    MatchId             UNIQUEIDENTIFIER NULL
);";

        public const string MatchByExternalReference =
@"UPDATE b SET b.MatchId = dp.DataPrincipalId
FROM #IncomingBatch b
JOIN dbo.DataPrincipals dp WITH (UPDLOCK, HOLDLOCK)
  ON dp.OrganizationId = @org AND dp.ExternalReferenceId = b.ExternalReferenceId AND dp.AnonymizedAt IS NULL
WHERE b.ExternalReferenceId IS NOT NULL;";

        public const string MatchByEmail =
@"UPDATE b SET b.MatchId = dp.DataPrincipalId
FROM #IncomingBatch b
JOIN dbo.DataPrincipals dp WITH (UPDLOCK, HOLDLOCK)
  ON dp.OrganizationId = @org AND dp.Email = b.Email AND dp.AnonymizedAt IS NULL
WHERE b.MatchId IS NULL AND b.Email IS NOT NULL;";

        // Only non-empty incoming values overwrite. Class is never reset to a default on update.
        public const string UpdateExisting =
@"UPDATE dp SET
    FullName = COALESCE(b.FullName, dp.FullName),
    Email = COALESCE(b.Email, dp.Email),
    Mobile = COALESCE(b.Mobile, dp.Mobile),
    ConsumerNo = COALESCE(b.ConsumerNo, dp.ConsumerNo),
    DateOfBirth = COALESCE(b.DateOfBirth, dp.DateOfBirth),
    ExternalReferenceId = COALESCE(dp.ExternalReferenceId, b.ExternalReferenceId),
    OrgUnitId = COALESCE(dp.OrgUnitId, @unit),
    Class = COALESCE(b.Class, dp.Class),
    PreferredLocale = COALESCE(b.PreferredLocale, dp.PreferredLocale),
    RequiresGuardianConsent = CASE WHEN COALESCE(b.Class, dp.Class) IN (N'child', N'person_with_disability') THEN 1 ELSE 0 END,
    UpdatedAt = SYSUTCDATETIME()
FROM dbo.DataPrincipals dp
JOIN #IncomingBatch b ON b.MatchId = dp.DataPrincipalId
WHERE dp.OrganizationId = @org AND dp.AnonymizedAt IS NULL;";

        // No password, no e-mail: people activate themselves later (OTP), nobody gets 1 crore welcome mails.
        public const string InsertNew =
@"INSERT INTO dbo.DataPrincipals
    (DataPrincipalId, OrganizationId, OrgUnitId, RoleId, ReferenceId, Mobile, Email, PasswordHash, IsActive, ConsumerNo,
     DisplayName, FullName, DateOfBirth, Class, PreferredLocale, RequiresGuardianConsent, AnonymizedAt, IsOnLegalHold,
     LegalHoldReason, CreatedAt, UpdatedAt, ExternalReferenceId)
SELECT
    b.PrincipalKey, @org, @unit, @role,
    N'PSD-' + LEFT(CONVERT(CHAR(6), SYSUTCDATETIME(), 12), 4) + N'-' + CAST(NEXT VALUE FOR dbo.DataPrincipalRefSeq AS NVARCHAR(11)),
    b.Mobile, b.Email, NULL, 1, b.ConsumerNo,
    NULL, b.FullName, b.DateOfBirth, COALESCE(b.Class, N'adult'), COALESCE(b.PreferredLocale, N'en-IN'),
    CASE WHEN b.Class IN (N'child', N'person_with_disability') THEN 1 ELSE 0 END, NULL, 0,
    NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), b.ExternalReferenceId
FROM #IncomingBatch b
WHERE b.MatchId IS NULL;";

        public static string InsertIdentifier(string kind, string column, string primaryExpression) =>
$@"INSERT INTO dbo.PrincipalIdentifiers (IdentifierId, DataPrincipalId, Kind, Value, IsPrimary, IsVerified)
SELECT NEWID(), COALESCE(b.MatchId, b.PrincipalKey), N'{kind}', b.{column}, {primaryExpression}, 1
FROM #IncomingBatch b
WHERE b.{column} IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.PrincipalIdentifiers i
                  WHERE i.DataPrincipalId = COALESCE(b.MatchId, b.PrincipalKey) AND i.Kind = N'{kind}' AND i.Value = b.{column});";

        public const string DropIncoming = "DROP TABLE #IncomingBatch;";

        public const string FindPrincipalRole =
            "SELECT TOP (1) Id FROM dbo.Roles WHERE OrganizationId = @org AND Name = N'DataPrincipal';";
    }
}
