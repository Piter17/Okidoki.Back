# Okidoki Audit Publisher

The regional worker reads entries from the SQL `AuditOutbox`, publishes
compressed `JSONL.gz` objects to a private S3/R2 bucket, and deletes outbox rows
only after the upload is acknowledged. The API does not connect to the archive
bucket.

## Flow

```mermaid
flowchart LR
    Client[Client] --> API[Okidoki.Api]
    API -->|same transaction for success| Outbox[(SQL AuditOutbox)]
    API -->|separate transaction for failed/denied| Outbox

    Publisher[Okidoki.Audit.Publisher]
    Outbox -->|claim and lease| Publisher
    Publisher -->|JSONL.gz with stable BatchId| S3[(Regional S3/R2)]
    Publisher -->|delete after confirmed PUT| Outbox
    Publisher -->|90-day lifecycle| S3
    Investigator[Query command] -->|List/Get without SQL| S3
```

The API needs `ConnectionStrings:AppDb`; it does not know the bucket endpoint
and does not wait for archive uploads. The publisher needs both SQL and regional
S3/R2 access.

| Process | SQL | S3/R2 |
| --- | --- | --- |
| API | writes `AuditOutbox` with the command transaction | not used |
| Publisher | reads, claims, leases, retries, and deletes published rows | uploads, startup access checks, and lifecycle configuration |
| `query` command | not used | lists and reads archive objects |

## Publisher startup

Startup completes before the claim loop begins:

1. Data annotations and `IOptions` validators check required fields and ranges.
2. `AuditPublisherInitializer` uses `HeadBucket` to verify the endpoint,
   credentials, bucket name, and effective access.
3. The same initializer verifies SQL connectivity and access to the
   `AuditOutbox` table.
4. The lifecycle installer configures the regional prefix with 90-day
   retention.
5. Only after every prerequisite succeeds does the host start
   `AuditOutboxWorker`.

If any startup dependency fails, the host does not claim batches. This
distinguishes a deployment/configuration failure from a failure of an
individual batch. `PublishAsync` still validates an empty batch, environment
and region consistency across events, and the schema version, but it does not
repeat process-wide startup checks.

## Configuration

Required settings:

```text
ConnectionStrings:AppDb
Audit:Environment
Audit:Region
Audit:S3:ServiceUrl
Audit:S3:BucketName
Audit:S3:AccessKeyId
Audit:S3:SecretAccessKey
```

`ConnectionStrings:AppDb` is required for the hosted publisher but not for
`query` or `init-bucket`.

Optional settings:

```text
Audit:S3:AuthenticationRegion=auto
Audit:S3:RetentionDays=90
Audit:Publisher:BatchSize=200
Audit:Publisher:LeaseSeconds=120
Audit:Publisher:IdleDelaySeconds=5
Audit:Publisher:MaxAttempts=10
```

The bucket must be dedicated to audit logs. At startup the worker replaces the
bucket lifecycle configuration with one rule for its regional prefix. The rule
expires current and noncurrent objects after 90 days by default; physical
deletion can occur later under the provider's SLA.

Pass secrets through the deployment platform's environment or secret store.
Do not commit credentials.

## Permissions

The publisher requires:

- SQL `SELECT`, lease-field `UPDATE`, and deletion of published outbox rows.
- S3/R2 `ListBucket` for the bucket check, `PutObject`, and
  `PutLifecycleConfiguration`.
- Lifecycle read permission can be useful for provider-specific diagnostics.

The `query` command requires `ListObjectsV2` and `GetObject`; it does not need
SQL, `PutObject`, or lifecycle permissions.

## Run the worker

```shell
dotnet run --project src/Okidoki.Audit.Publisher
```

Each region must use a different `Audit:Region`, endpoint, and bucket. Multiple
workers may serve one region: the SQL lease and application lock serialize batch
claims. Every batch has a stable `BatchId`, and a retry uploads to the same
object key.

For operator commands, bucket setup, and the project-wide runbook, see
[instructions.md](../../instructions.md).

## Regions and multiple instances

Each API call stores `Environment`, `Region`, `InstanceId`, and the audit event
in the outbox envelope. With shared SQL, a worker for `eu-west` claims only
`eu-west` records and cannot claim `us-east` records. Each region needs its own
dedicated bucket because `PutLifecycleConfiguration` replaces the bucket
configuration rather than adding an isolated regional rule.

Several workers for the same region are safe:

- A crash before upload leaves the batch eligible for retry after the lease
  expires.
- A crash after upload but before acknowledgement causes another `PUT` to the
  same key.
- After acknowledgement, the outbox no longer contains the published batch.

Unparseable payloads are quarantined individually. A batch exceeding
`Audit:Publisher:MaxAttempts` is also excluded from further retries so it does
not block newer regional entries. The
`okidoki.audit.outbox.quarantined` metric requires an operational alert and
manual investigation; quarantine does not delete the evidence.

Non-`Succeeded` outcomes do not use the HTTP request cancellation token for
their audit write. They have a separate timeout and can be interrupted by
process shutdown, which prevents a disconnected client from erasing `Denied`
or `Failed` evidence.

## Query the archive

The worker provides an investigation query mode:

```shell
dotnet run --project src/Okidoki.Audit.Publisher -- query \
  --from 2026-09-01T00:00:00Z \
  --to 2026-12-01T00:00:00Z \
  --action guild.member.kick
```

Available filters are `--actor-id`, `--action`, `--target-kind`, `--target-id`,
`--outcome`, `--from`, `--to`, `--before-id`, and `--limit`. Results are JSON
Lines in newest-first order. To obtain a cross-region view, run the command for
each regional configuration and merge the results outside the publisher.

Query mode scans the archive prefix and is intended for investigations rather
than frequent interactive API requests.

## Failure handling

- Retries use exponential backoff and jitter.
- A batch leaves the outbox only after a confirmed upload.
- A crash after upload but before acknowledgement retries the same key.
- A crash after claim allows another worker to claim the batch after lease
  expiry.
- `okidoki.audit.outbox.pending`,
  `okidoki.audit.outbox.oldest_age_seconds`,
  `okidoki.audit.outbox.quarantined`, and attempt/error counters support
  monitoring.
