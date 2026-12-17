# High-volume ingestion (1 crore data principals)

Implements `PrivacyGuard_1Cr_Ingestion_Architecture_Blueprint.pdf`: RAM channel -> staging database -> set-based upsert.

```
Direct DB / Webhook / On-Prem Agent
        |  5,000-row chunks
        v
 ChunkIngestionPipeline  (bounded Channel, capacity 5 = backpressure)
        |
 StagingWriterService    (SqlBulkCopy, one transaction per chunk)      -> PrivacyGuard_Staging (RECOVERY SIMPLE)
        |                                                                IngestionJobs / IngestionChunks / TempDataPrincipals
 StagingReaderService    (claim -> validate -> UPDATE+INSERT -> delete) -> PrivacyGuard.DataPrincipals (+ PrincipalIdentifiers)
```

## 1. One-time setup

1. `dotnet ef migrations add AddHighVolumeIngestion --project PrivacyGuard`
   then `dotnet ef database update --project PrivacyGuard`.
   It adds `DataPrincipals.ExternalReferenceId`, two lookup indexes, `ProviderCredentials`, `IngestionJobRecords`.
2. Start the app. It creates `PrivacyGuard_Staging` (needs CREATE DATABASE right; otherwise run `staging_database.sql`
   by hand and set `Ingestion:AutoCreateStagingDatabase` to `false`). Until the migration is applied the pipeline stays
   "not ready" (`GET /api/ingestion/status` shows why) and retries every 30 seconds.
3. Restart once so the new permissions `Ingestion.View` / `Ingestion.Manage` are seeded; give them to the roles that need them.

## 2. Channels

### Direct DB (pull)
`POST /api/ingestion/direct-db/start` `{ "dataSourceId": "...", "schemaName": "dbo", "tableName": "students", "orgUnitId": null }`
Uses the data source's existing read-only login and its confirmed column mappings (Name, Email, Phone, Date of birth +
the lookup key). Reads with `WHERE key > @last ORDER BY key` (never OFFSET). The checkpoint is saved in the same
transaction as the staged rows, so a restart continues after the last durable chunk. One running job per data source.

### Inbound webhook (push)
1. Admin creates a credential: `POST /api/ingestion/provider-credentials` `{ "name": "College ERP", "expiresInDays": 365 }`.
   The response shows `providerKey` and `signingSecret` once.
2. The ERP sends `POST /api/v1/webhooks/data-principals/batch` (alias `/api/v1/webhooks/dataprincipals`):

```
X-Provider-Key:      kpk_...
X-Kavach-Signature:  hex( HMAC-SHA256( signingSecret as UTF-8, exact request body bytes ) )
Content-Type:        application/json            (Content-Encoding: gzip is allowed; sign the compressed bytes)

{ "jobId": null, "batchId": "<your guid>", "sourceSystem": "College ERP", "isFinalBatch": false,
  "records": [ { "externalReferenceId": "S-1001", "fullName": "Asha Rao", "email": "asha@example.com",
                 "phoneNumber": "+91 98765 43210", "consumerNo": null, "dateOfBirth": "2004-05-17",
                 "class": "adult", "preferredLocale": "en-IN" } ] }
```
Answer `202 { jobId, chunkIds, received }`. Send that `jobId` on every later batch and `isFinalBatch: true` on the last one.
Up to 10,000 records per request. Re-sending the same `batchId` is safe.

```bash
BODY='{"batchId":"11111111-1111-1111-1111-111111111111","isFinalBatch":true,"records":[{"externalReferenceId":"S-1","email":"a@b.co"}]}'
SIG=$(printf '%s' "$BODY" | openssl dgst -sha256 -hmac "$SECRET" -hex | sed 's/^.* //')
curl -i https://HOST/api/v1/webhooks/data-principals/batch -H "X-Provider-Key: $KEY" -H "X-Kavach-Signature: $SIG" \
     -H "Content-Type: application/json" --data-binary "$BODY"
```
| Answer | Meaning |
|---|---|
| 202 | Rows are durably staged. Safe to move on. |
| 401 | Unknown/expired/revoked key, or signature does not match the body. |
| 400 | Bad JSON, too many records, empty `records`. |
| 404 / 409 | Unknown job / job already closed. |
| 503 + `Retry-After` | Pipeline busy or not ready. Resend the same batch. |

### On-Prem agent (push from inside the firewall)
Project `PrivacyGuard.OnPremAgent` (Windows Service / systemd / console). Configure `appsettings.json`
(`ServerUrl`, `ProviderKey`, table, key column, column map) and give the secrets as environment variables
`Agent__SigningSecret` and `Agent__ConnectionString`. It reads `key > LastSyncedId`, gzips, signs and posts over HTTPS.
`checkpoint.json` moves forward only after a 202. A power cut resumes from the exact last acknowledged id. The key column must be a whole number that only grows.

## 3. Watching a job
`GET /api/ingestion/jobs` (newest jobs of the organisation), `GET /api/ingestion/jobs/{id}` (counters, status), `GET /api/ingestion/jobs/{id}/failures` (quarantined rows, e-mail masked),
`GET /api/ingestion/status` (ready flag, rows waiting in RAM). Start and end of every job also land in the audited `IngestionJobRecords`.
`TotalInserted + TotalUpdated + TotalFailed` can be lower than `TotalReceived`: the difference is the same person appearing twice inside one chunk (merged into one).

## 4. Where this differs from the PDF, and why
| PDF | Here | Reason |
|---|---|---|
| Webhook answers 202 after putting the chunk in RAM | 202 only after the rows are on disk | RAM-only acknowledgement loses data on a crash, which the PDF itself forbids. |
| Claim by `UPDLOCK, READPAST` on rows of `TempDataPrincipals` | Claim on a small `IngestionChunks` queue table | Row-level claiming of a multi-row chunk can deadlock with two readers. |
| T-SQL `MERGE` | `UPDATE` + `INSERT` in one transaction with `UPDLOCK, HOLDLOCK` | MERGE cannot use `NEXT VALUE FOR` (collision-free `ReferenceId`) and has known concurrency bugs. |
| Staging columns = main column sizes | Staging columns are wider | An over-long value must be quarantined, not fail the whole 5,000-row bulk copy. |
| Nonclustered index INCLUDEs every column | Narrow `(ChunkId, Status)` index | Halves write cost. |
| Dedupe on `(OrganizationId, Email)` / `(OrganizationId, ExternalReferenceId)` | Same, using non-unique indexes | Existing data may already hold repeats; a unique index would break the migration. |

## 5. Limits you should know
* Needs SQL Server permissions: bulk insert into the staging DB, `UPDATE/INSERT` on `DataPrincipals`/`PrincipalIdentifiers`, `NEXT VALUE FOR dbo.DataPrincipalRefSeq` (created automatically).
* Per-person audit rows are not written (1 crore hash-chained rows would not be practical). The audit trail has one start and one end record per job.
* A person erased earlier and still present in the source will be created again by the next load. Erase at the source too, or filter them there.
* Several app instances may run the Reader safely. Only run a Direct DB job from one instance (resume-after-restart picks it up on every instance).
* The signature covers the body only (as in the PDF). A captured request could be replayed; because loads are idempotent upserts the damage is old data overwriting newer data. A timestamp header inside the signed text is the usual hardening.
* Throughput numbers in the PDF (about 100 ms per 5,000 rows, under 60 MB RAM) are targets: measure them with your own load test before promising them.
