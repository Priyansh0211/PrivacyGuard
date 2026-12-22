# High-volume ingestion (1 crore data principals)

Implements `PrivacyGuard_1Cr_Ingestion_Architecture_Blueprint.pdf`: RAM channel -> staging database -> set-based upsert.

```
Direct DB / Webhook (API Bridge)
        |  5,000-row chunks
        v
 ChunkIngestionPipeline  (bounded Channel, capacity 5 = backpressure)
        |
 StagingWriterService    (SqlBulkCopy, one transaction per chunk)      -> PrivacyGuard_Staging (RECOVERY SIMPLE)
        |                                                                IngestionJobs / IngestionChunks / TempDataPrincipals
 StagingReaderService    (claim -> validate -> UPDATE+INSERT -> delete) -> PrivacyGuard.DataPrincipals (+ PrincipalIdentifiers, PrincipalIdentityMaps)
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

### Inbound webhook (push) — API Bridge sources
1. Admin adds a data source with connection mode **ApiBridge** (no host, no logins: Kavach never connects to it).
2. Admin creates a webhook key for it: `POST /api/ingestion/provider-credentials`
   `{ "dataSourceId": "<ApiBridge source id>", "name": "College ERP", "expiresInDays": 365 }`.
   The response shows `providerKey` and `signingSecret` once. Each key belongs to one ApiBridge source.
3. The ERP sends `POST /api/v1/webhooks/data-principals/batch` (alias `/api/v1/webhooks/dataprincipals`):

```
X-Provider-Key:      kpk_...
X-Kavach-Timestamp:  current Unix time in seconds, e.g. 1766050000
X-Kavach-Signature:  hex( HMAC-SHA256( signingSecret as UTF-8, "<timestamp>." + exact request body bytes ) )
Content-Type:        application/json            (Content-Encoding: gzip is allowed; sign the compressed bytes)

{ "jobId": null, "batchId": "<your guid>", "sourceSystem": "College ERP", "isFinalBatch": false,
  "records": [ { "externalReferenceId": "S-1001", "fullName": "Asha Rao", "email": "asha@example.com",
                 "phoneNumber": "+91 98765 43210", "consumerNo": null, "dateOfBirth": "2004-05-17",
                 "class": "adult", "preferredLocale": "en-IN" } ] }
```
Answer `202 { jobId, chunkIds, received }`. Send that `jobId` on every later batch and `isFinalBatch: true` on the last one.
Up to 10,000 records per request. Re-sending the same `batchId` is safe. Always send `externalReferenceId` (the
person's id in your system): Kavach links it to the person for this source, and erasure/DSAR requests use it.
A request whose timestamp is more than 5 minutes away from Kavach's clock is refused (replay protection).

```bash
BODY='{"batchId":"11111111-1111-1111-1111-111111111111","isFinalBatch":true,"records":[{"externalReferenceId":"S-1","email":"a@b.co"}]}'
TS=$(date +%s)
SIG=$( { printf '%s.' "$TS"; printf '%s' "$BODY"; } | openssl dgst -sha256 -hmac "$SECRET" -hex | sed 's/^.* //')
curl -i https://HOST/api/v1/webhooks/data-principals/batch -H "X-Provider-Key: $KEY" -H "X-Kavach-Timestamp: $TS" \
     -H "X-Kavach-Signature: $SIG" -H "Content-Type: application/json" --data-binary "$BODY"
```
| Answer | Meaning |
|---|---|
| 202 | Rows are durably staged. Safe to move on. |
| 401 | Unknown/expired/revoked key, source switched off, missing/old timestamp, or signature does not match. |
| 400 | Bad JSON, too many records, empty `records`. |
| 429 | Too many requests from this address (default 300 per minute). Wait `Retry-After` seconds. |
| 503 | Kavach is not ready or busy. Retry the same batch after `Retry-After` seconds. |

### Erasure and DSAR on API Bridge sources (Kavach → source system)
Kavach never logs in to an API Bridge database, so for an erasure or DSAR job it **asks the source system** to do it.

Setup (Admin): set `apiBridgeEndpointUrl` on the data source (https only; the host must be public unless
`Connectors:AllowPrivateNetworkTargets` is true) and create the outbound secret:
`POST /api/DataSources/{id}/api-bridge/secret` → `{ signingSecret }` (shown once). Set `ApiBridge:PublicBaseUrl`
in appsettings (e.g. `https://kavach.college.in`) so the request carries the callback address.

Kavach sends (one request per job step, the person's key(s) only, never name or e-mail):
```
POST <apiBridgeEndpointUrl>
X-Kavach-Timestamp:  Unix seconds
X-Kavach-Signature:  sha256=hex( HMAC-SHA256( outbound signingSecret, "<timestamp>." + body ) )
X-Kavach-Request-Id: <requestId>
{ "requestId": "...", "type": "erasure" | "dsar_export", "dataSourceId": "...", "jobId": "...",
  "externalKeys": ["S-1001"], "callbackUrl": "https://kavach.../api/v1/webhooks/api-bridge/results", "sentAtUtc": "..." }
```
The source system checks the signature and the time (refuse if older than 5 minutes), then answers:
* **200** with the result at once: `{ "requestId": "...", "status": "completed" | "not_found" | "failed",
  "affectedRecords": 3, "message": "...", "data": { "tables": [ { "title": "Students", "rows": [ { "StudentId": "S-1001", ... } ] } ] } }`
  (`data` only for `dsar_export`).
* **202** when the work takes longer. It then POSTs the same JSON to `callbackUrl`, signed with **its webhook key**
  (headers `X-Provider-Key`, `X-Kavach-Timestamp`, `X-Kavach-Signature`, same rule as the batch webhook).
  Kavach answers 200 `Recorded` (or `AlreadyRecorded` for a repeat) and the job continues.
* 408 / 429 / 5xx or no answer: Kavach retries the job later. Other 4xx: the step fails until the setup is fixed.
* Treat a repeated `requestId` as the same request (Kavach may send again after a crash).
While waiting, the step shows **WaitingForSource** (status 6); the job looks again every `ApiBridge:PollMinutes`
(15) and gives up after `ApiBridge:MaxWaitDays` (7) without an answer. The erasure certificate records the source
system's confirmation (Kavach cannot verify that database itself, so `VerifiedZeroAfter` stays false).

### How a row finds its person (both channels)
1. Same data source + same key → the same record (values updated).
2. Otherwise e-mail or mobile, across all sources, **and the first name must agree** ("Rohan S." = "Rohan Sharma",
   "Arjun" ≠ "Anika"): only empty fields are filled, the key is linked to that person.
3. Nobody found → a new person; the key is linked.
4. Real doubt (two people with the same first name and contact, a person who already has another key in this source,
   two rows landing on one person) → not loaded; the row appears in the job's failures as "Review: …" for a manual link.
Different keys of one source are always different people; keys of different sources are never compared.

## 5. Limits you should know
* Needs SQL Server permissions: bulk insert into the staging DB, `UPDATE/INSERT` on `DataPrincipals`/`PrincipalIdentifiers`, `NEXT VALUE FOR dbo.DataPrincipalRefSeq` (created automatically).
* Per-person audit rows are not written (1 crore hash-chained rows would not be practical). The audit trail has one start and one end record per job.
* A key that belongs to an erased person is not loaded again: the row goes to review. Erase at the source too.
* Several app instances may run the Reader safely. Only run a Direct DB job from one instance (resume-after-restart picks it up on every instance).
* Throughput numbers in the PDF (about 100 ms per 5,000 rows, under 60 MB RAM) are targets: measure them with your own load test before promising them.
