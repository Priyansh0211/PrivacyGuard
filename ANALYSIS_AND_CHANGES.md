# PrivacyGuard: project analysis and what was implemented from the 1 Crore blueprint

## 1. What the project is today
* One ASP.NET Core project (`PrivacyGuard`, .NET 10), not the layered Api/Application/Domain/Infrastructure split. ~400 C# files, EF Core 10 + SQL Server, JWT, multi-tenant by `OrganizationId` claim, hash-chained `AuditLogs`, DPDP consent/notice/DSAR/grievance/breach modules, multi-DB connectors (SQL Server, MySQL, PostgreSQL) for schema discovery, DSAR export and erasure, retention + legal hold.
* Bulk import = **CSV upload only** (`BulkImportService`): reads the whole file into a `List`, then `AddRange` through EF. Fine for thousands of rows; at 1 crore it exhausts memory and bloats the transaction log.

## 2. PDF versus the code (before my changes)
| PDF says | Real state |
|---|---|
| Direct DB Connector **Implemented**, keyset reads of 5,000 rows | **Not true.** Connectors exist for discovery/sampling/DSAR/erasure. Nothing reads people from a source in pages. |
| Phase 2 "Core Ready": staging DB, writer + reader threads | Nothing: no `Channel`, no `SqlBulkCopy`, no staging DB, no background reader. |
| Dedupe on `(OrgId, Email)` / `(OrgId, ExternalReferenceId)` | No `ExternalReferenceId` field, and no index on `DataPrincipals` by org + email. |
| Webhook, `ProviderCredentials`, HMAC, On-Prem Agent | Not present. |
| Legal Hold guard on erasure and retention | **Present** (`IsOnLegalHold` checked in erasure and retention). |
| Retention in bounded `.Take(1000)` batches | Partly: batches of 50, but it first loads **all** eligible ids into memory. Will hurt at crore scale (not changed). |
| Stage 3: first login with 5-minute e-mail OTP | OTP exists for registration / forgot-password. A principal can activate through forgot-password, but there is no dedicated JIT first-login flow (not changed). |
| Stage 4: outbound HMAC webhook to the client ERP on consent change; `WebhookDeliveryLogs` | Not present (not changed; separate feature). |

Problems found in the PDF itself: (1) the webhook returns 202 after the RAM enqueue, which loses data on a crash; (2) `SELECT ... UPDLOCK, READPAST` per row can split a chunk between two readers; (3) T-SQL `MERGE` cannot use a sequence; (4) staging columns sized like the main table turn one long value into a failed 5,000-row bulk copy; (5) "~25k rows (5 chunks)" vs "~30 MB" vs "40 MB" vs "60 MB": the numbers disagree, measure them.

## 3. Security finding (act on this first)
`appsettings.json` in the zip contains real-looking secrets: the SQL password, a Gmail app password and the JWT signing key. If this repository was ever pushed (the zip is named `-main`, so probably GitHub), treat them as leaked: rotate all three, move them to environment variables / user-secrets, and purge them from git history. I did not copy or change them.

## 4. What I built (new code is compiled against stubs only, see section 6)
New, `PrivacyGuard/Ingestion/`: `IngestionOptions`, `IngestionModels`, `IngestionRuntime`, `StagingSchema`, `IngestionBootstrapService` (creates staging DB, crash recovery, readiness), `ChunkIngestionPipeline` (bounded channel, backpressure), `StagingWriterService`, `StagingReaderService`, `IngestionMainSql`, `IngestionRowValidator`, `IngestionJobStore`, `IngestionAuditRecorder`, `DirectDbIngestionService`, `ProviderCredentialStore`.
New: `Controllers/IngestionController.cs`, `Controllers/IngestionWebhookController.cs`, `Models/ProviderCredential.cs`, `Models/IngestionJobRecord.cs`, `PrivacyGuard.OnPremAgent/` (worker project), `docs/ingestion/README.md`, `docs/ingestion/staging_database.sql`.
Changed: `Models/DataPrincipal.cs` (+`ExternalReferenceId`), `Helper/DataPrincipalAnonymizer.cs` (clears it on erasure), `Data/ApplicationDbContext.cs` (DbSets, 2 lookup indexes, audit redaction of the secret and external id), `Data/DataSeeder.cs` (+ `Ingestion.View/Manage`), `Program.cs` (registrations), `appsettings.json` (`Ingestion` section), `PrivacyGuard.slnx`.

## 5. What you must do to run it
1. `dotnet ef migrations add AddHighVolumeIngestion` then `dotnet ef database update`.
2. Rotate the leaked secrets (section 3).
3. Start the app, open `GET /api/ingestion/status`, expect `ready: true`.
4. Load-test with synthetic data (10 lakh first, then 1 crore) and record RAM, rows/second, log growth.

## 6. How far it was verified (honest)
* Compiled with the .NET 10 SDK: all new ingestion files, both controllers and the agent compile with **0 errors, 0 warnings**, but against **hand-written stubs** of `Microsoft.Data.SqlClient`, EF Core, MySqlConnector and Npgsql (NuGet is unreachable here). A mismatch between a stub and the real package API could still show up as a compile error on your machine: send me the error text and I fix it.
* Run and passed (20 checks): row validation, phone/DOB/class/locale rules, in-chunk de-duplication, HMAC sign/verify and tamper detection.
* **Not run:** the T-SQL (no SQL Server here), the EF migration, the full application, real Direct DB / webhook / agent traffic, throughput. I reviewed the SQL line by line, but it has never been executed. Test on a copy of the database first.
