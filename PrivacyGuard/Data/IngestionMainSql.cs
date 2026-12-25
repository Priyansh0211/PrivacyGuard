namespace PrivacyGuard.Data
{
    /// <summary>
    /// The set-based upsert into the main database, run in one transaction by IngestionMergeRepository.
    /// Written as UPDATE + INSERT instead of T-SQL MERGE: MERGE cannot use NEXT VALUE FOR (collision-free ReferenceId)
    /// and has well-known concurrency bugs. Lookups use UPDLOCK + HOLDLOCK, so two writers cannot insert the same
    /// person or the same key twice.
    ///
    /// How a row finds its person (one Kavach person can have records in many databases):
    ///   1. Same data source + same key (PrincipalIdentityMap)  -> the same record: incoming values win.
    ///   2. Otherwise e-mail or mobile, across all sources       -> exactly one person: only empty fields are filled,
    ///                                                              and the key is linked to that person.
    ///   3. No person found                                      -> a new person, and the key is linked.
    /// Step 2 only accepts a person whose first name agrees ("Rohan S." = "Rohan Sharma", "Arjun" <> "Anika"), so brothers
    /// and sisters who share a parent's e-mail or phone stay separate people. Different keys of one source are always
    /// different people. A row goes to review (not loaded) only on real doubt: two people with the same first name and
    /// contact, a person who already has another key in this same source, or two rows of the batch landing on one person.
    /// A key of person A in one database is never compared with a key of another database (Hostel 101 is not Admission 101).
    /// </summary>
    internal static class IngestionMainSql
    {
        public const string CreateIncoming =
@"CREATE TABLE #IncomingBatch (
    RowNo               INT NOT NULL PRIMARY KEY,
    TempId              BIGINT NOT NULL,
    PrincipalKey        UNIQUEIDENTIFIER NOT NULL,
    KeyHash             NVARCHAR(128) COLLATE DATABASE_DEFAULT NULL,
    EncKey              NVARCHAR(MAX) COLLATE DATABASE_DEFAULT NULL,
    Email               NVARCHAR(100) COLLATE DATABASE_DEFAULT NULL,
    FullName            NVARCHAR(150) COLLATE DATABASE_DEFAULT NULL,
    FirstName           NVARCHAR(150) COLLATE DATABASE_DEFAULT NULL,
    Mobile              NVARCHAR(15)  COLLATE DATABASE_DEFAULT NULL,
    ConsumerNo          NVARCHAR(50)  COLLATE DATABASE_DEFAULT NULL,
    DateOfBirth         DATETIME2 NULL,
    Class               NVARCHAR(30)  COLLATE DATABASE_DEFAULT NULL,
    PreferredLocale     NVARCHAR(10)  COLLATE DATABASE_DEFAULT NULL,
    MatchId             UNIQUEIDENTIFIER NULL,
    MatchKind           TINYINT NULL,          -- 1 = same source key, 2 = e-mail / mobile
    Review              NVARCHAR(300) COLLATE DATABASE_DEFAULT NULL
);
CREATE TABLE #Cand (RowNo INT NOT NULL, PrincipalId UNIQUEIDENTIFIER NOT NULL);";

        // ---- needs @ds ---------------------------------------------------------------------------------------------

        public const string ReviewErasedKeys =
@"UPDATE b SET b.Review = N'This key belongs to a person whose data was erased. Check the source before loading it again.'
FROM #IncomingBatch b
WHERE b.KeyHash IS NOT NULL
  AND EXISTS (SELECT 1 FROM dbo.PrincipalIdentityMaps m
              JOIN dbo.DataPrincipals dp ON dp.DataPrincipalId = m.DataPrincipalId
              WHERE m.OrganizationId = @org AND m.DataSourceId = @ds AND m.ExternalKeyHmacHash = b.KeyHash
                AND dp.AnonymizedAt IS NOT NULL);";

        public const string MatchBySourceKey =
@"UPDATE b SET b.MatchId = m.DataPrincipalId, b.MatchKind = 1
FROM #IncomingBatch b
JOIN dbo.PrincipalIdentityMaps m WITH (UPDLOCK, HOLDLOCK)
  ON m.OrganizationId = @org AND m.DataSourceId = @ds AND m.ExternalKeyHmacHash = b.KeyHash
JOIN dbo.DataPrincipals dp ON dp.DataPrincipalId = m.DataPrincipalId AND dp.AnonymizedAt IS NULL
WHERE b.KeyHash IS NOT NULL AND b.Review IS NULL;";

        // ---- candidates by e-mail / mobile, in DataPrincipals and in PrincipalIdentifiers --------------------------

        public const string FindCandidates =
@"INSERT INTO #Cand (RowNo, PrincipalId)
SELECT b.RowNo, dp.DataPrincipalId FROM #IncomingBatch b
JOIN dbo.DataPrincipals dp WITH (UPDLOCK, HOLDLOCK)
  ON dp.OrganizationId = @org AND dp.Email = b.Email AND dp.AnonymizedAt IS NULL
WHERE b.MatchId IS NULL AND b.Review IS NULL AND b.Email IS NOT NULL;

INSERT INTO #Cand (RowNo, PrincipalId)
SELECT b.RowNo, dp.DataPrincipalId FROM #IncomingBatch b
JOIN dbo.DataPrincipals dp WITH (UPDLOCK, HOLDLOCK)
  ON dp.OrganizationId = @org AND dp.Mobile = b.Mobile AND dp.AnonymizedAt IS NULL
WHERE b.MatchId IS NULL AND b.Review IS NULL AND b.Mobile IS NOT NULL;

INSERT INTO #Cand (RowNo, PrincipalId)
SELECT b.RowNo, i.DataPrincipalId FROM #IncomingBatch b
JOIN dbo.PrincipalIdentifiers i ON i.Kind = N'Email' AND i.Value = b.Email
JOIN dbo.DataPrincipals dp ON dp.DataPrincipalId = i.DataPrincipalId AND dp.OrganizationId = @org AND dp.AnonymizedAt IS NULL
WHERE b.MatchId IS NULL AND b.Review IS NULL AND b.Email IS NOT NULL;

INSERT INTO #Cand (RowNo, PrincipalId)
SELECT b.RowNo, i.DataPrincipalId FROM #IncomingBatch b
JOIN dbo.PrincipalIdentifiers i ON i.Kind = N'Mobile' AND i.Value = b.Mobile
JOIN dbo.DataPrincipals dp ON dp.DataPrincipalId = i.DataPrincipalId AND dp.OrganizationId = @org AND dp.AnonymizedAt IS NULL
WHERE b.MatchId IS NULL AND b.Review IS NULL AND b.Mobile IS NOT NULL;";

        // A shared e-mail / phone (parent's) is not enough: the first name must agree too. A row or a person without a
        // name gives no evidence either way and keeps its candidates.
        public const string DropOtherFirstNames =
@"DELETE c
FROM #Cand c
JOIN #IncomingBatch b ON b.RowNo = c.RowNo
JOIN dbo.DataPrincipals dp ON dp.DataPrincipalId = c.PrincipalId
WHERE b.FirstName IS NOT NULL
  AND dp.FullName IS NOT NULL AND LTRIM(dp.FullName) <> N''
  AND REPLACE(LOWER(LEFT(LTRIM(dp.FullName), CHARINDEX(N' ', LTRIM(dp.FullName) + N' ') - 1)), N'.', N'') <> b.FirstName;";

        public const string ReviewManyCandidates =
@"UPDATE b SET b.Review = N'The e-mail or phone matches more than one person with this first name. Link it by hand in Identity Links.'
FROM #IncomingBatch b
WHERE b.MatchId IS NULL AND b.Review IS NULL
  AND (SELECT COUNT(DISTINCT c.PrincipalId) FROM #Cand c WHERE c.RowNo = b.RowNo) > 1;";

        // needs @ds
        public const string ReviewAlreadyLinkedInSource =
@"UPDATE b SET b.Review = N'The e-mail or phone belongs to a person who already has another record in this source. Link it by hand in Identity Links.'
FROM #IncomingBatch b
WHERE b.MatchId IS NULL AND b.Review IS NULL
  AND EXISTS (SELECT 1 FROM #Cand c
              JOIN dbo.PrincipalIdentityMaps m
                ON m.OrganizationId = @org AND m.DataSourceId = @ds AND m.DataPrincipalId = c.PrincipalId
              WHERE c.RowNo = b.RowNo);";

        public const string MatchByContact =
@"UPDATE b SET b.MatchId = c.PrincipalId, b.MatchKind = 2
FROM #IncomingBatch b
JOIN (SELECT DISTINCT RowNo, PrincipalId FROM #Cand) c ON c.RowNo = b.RowNo
WHERE b.MatchId IS NULL AND b.Review IS NULL;";

        // Two rows of one batch must not land on one person (e.g. a key row and a contact row): the contact row waits.
        public const string ReviewSamePersonTwice =
@"UPDATE b SET b.Review = N'Several records in this batch point to the same person. Link them by hand in Identity Links.',
             b.MatchId = NULL, b.MatchKind = NULL
FROM #IncomingBatch b
WHERE b.MatchKind = 2
  AND (SELECT COUNT(*) FROM #IncomingBatch o WHERE o.MatchId = b.MatchId) > 1;";

        // ---- write ---------------------------------------------------------------------------------------------------

        // Same record of the same source: non-empty incoming values overwrite. Class is never reset to a default.
        public const string UpdateBySourceKey =
@"UPDATE dp SET
    FullName = COALESCE(b.FullName, dp.FullName),
    Email = COALESCE(b.Email, dp.Email),
    Mobile = COALESCE(b.Mobile, dp.Mobile),
    ConsumerNo = COALESCE(b.ConsumerNo, dp.ConsumerNo),
    DateOfBirth = COALESCE(b.DateOfBirth, dp.DateOfBirth),
    OrgUnitId = COALESCE(dp.OrgUnitId, @unit),
    Class = COALESCE(b.Class, dp.Class),
    PreferredLocale = COALESCE(b.PreferredLocale, dp.PreferredLocale),
    RequiresGuardianConsent = CASE WHEN COALESCE(b.Class, dp.Class) IN (N'child', N'person_with_disability') THEN 1 ELSE 0 END,
    UpdatedAt = SYSUTCDATETIME()
FROM dbo.DataPrincipals dp
JOIN #IncomingBatch b ON b.MatchId = dp.DataPrincipalId
WHERE b.MatchKind = 1 AND b.Review IS NULL AND dp.OrganizationId = @org AND dp.AnonymizedAt IS NULL;";

        // Found through e-mail / mobile from another source: only empty fields are filled, nothing is overwritten
        // (another system may spell the name differently; it must not flip back and forth on every load).
        public const string FillByContact =
@"UPDATE dp SET
    FullName = COALESCE(dp.FullName, b.FullName),
    Email = COALESCE(dp.Email, b.Email),
    Mobile = COALESCE(dp.Mobile, b.Mobile),
    ConsumerNo = COALESCE(dp.ConsumerNo, b.ConsumerNo),
    DateOfBirth = COALESCE(dp.DateOfBirth, b.DateOfBirth),
    OrgUnitId = COALESCE(dp.OrgUnitId, @unit),
    PreferredLocale = COALESCE(dp.PreferredLocale, b.PreferredLocale),
    UpdatedAt = SYSUTCDATETIME()
FROM dbo.DataPrincipals dp
JOIN #IncomingBatch b ON b.MatchId = dp.DataPrincipalId
WHERE b.MatchKind = 2 AND b.Review IS NULL AND dp.OrganizationId = @org AND dp.AnonymizedAt IS NULL;";

        // No password, no e-mail: people activate themselves later (OTP), nobody gets 1 crore welcome mails.
        public const string InsertNew =
@"INSERT INTO dbo.DataPrincipals
    (DataPrincipalId, OrganizationId, OrgUnitId, RoleId, ReferenceId, Mobile, Email, PasswordHash, IsActive, ConsumerNo,
     DisplayName, FullName, DateOfBirth, Class, PreferredLocale, RequiresGuardianConsent, AnonymizedAt, IsOnLegalHold,
     LegalHoldReason, CreatedAt, UpdatedAt)
SELECT
    b.PrincipalKey, @org, @unit, @role,
    N'PSD-' + LEFT(CONVERT(CHAR(6), SYSUTCDATETIME(), 12), 4) + N'-' + CAST(NEXT VALUE FOR dbo.DataPrincipalRefSeq AS NVARCHAR(11)),
    b.Mobile, b.Email, NULL, 1, b.ConsumerNo,
    NULL, b.FullName, b.DateOfBirth, COALESCE(b.Class, N'adult'), COALESCE(b.PreferredLocale, N'en-IN'),
    CASE WHEN b.Class IN (N'child', N'person_with_disability') THEN 1 ELSE 0 END, NULL, 0,
    NULL, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM #IncomingBatch b
WHERE b.MatchId IS NULL AND b.Review IS NULL;";

        // needs @ds. New people and people found by e-mail/mobile get this source's key linked to them.
        public const string LinkSourceKeys =
@"INSERT INTO dbo.PrincipalIdentityMaps
    (Id, OrganizationId, DataPrincipalId, DataSourceId, EncryptedExternalKey, ExternalKeyHmacHash, CreatedAtUtc)
SELECT NEWID(), @org, COALESCE(b.MatchId, b.PrincipalKey), @ds, b.EncKey, b.KeyHash, SYSUTCDATETIME()
FROM #IncomingBatch b
WHERE b.Review IS NULL AND b.KeyHash IS NOT NULL AND b.EncKey IS NOT NULL
  AND (b.MatchKind IS NULL OR b.MatchKind = 2)
  AND NOT EXISTS (SELECT 1 FROM dbo.PrincipalIdentityMaps m
                  WHERE m.OrganizationId = @org AND m.DataSourceId = @ds AND m.ExternalKeyHmacHash = b.KeyHash);";

        public static string InsertIdentifier(string kind, string column, string primaryExpression) =>
$@"INSERT INTO dbo.PrincipalIdentifiers (IdentifierId, DataPrincipalId, Kind, Value, IsPrimary, IsVerified)
SELECT NEWID(), COALESCE(b.MatchId, b.PrincipalKey), N'{kind}', b.{column}, {primaryExpression}, 1
FROM #IncomingBatch b
WHERE b.Review IS NULL AND b.{column} IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.PrincipalIdentifiers i
                  WHERE i.DataPrincipalId = COALESCE(b.MatchId, b.PrincipalKey) AND i.Kind = N'{kind}' AND i.Value = b.{column});";

        public const string SelectReview = "SELECT TempId, Review FROM #IncomingBatch WHERE Review IS NOT NULL;";

        public const string DropIncoming = "DROP TABLE #IncomingBatch; DROP TABLE #Cand;";

        public const string FindPrincipalRole =
            "SELECT TOP (1) Id FROM dbo.Roles WHERE OrganizationId = @org AND Name = N'DataPrincipal';";
    }
}
