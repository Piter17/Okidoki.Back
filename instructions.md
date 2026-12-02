# Project Instructions

This document contains day-to-day development and operator procedures for the
whole backend. For initial local setup, use [installation.md](installation.md).
For unfinished work and verification plans, use
[devroadmap](devroadmap/README.md).

## Repository-wide commands

Run commands from the repository root unless a command says otherwise.

```bash
dotnet restore Okidoki.Srv.slnx
dotnet tool restore
dotnet build Okidoki.Srv.slnx
dotnet test Okidoki.Srv.slnx
dotnet tool run csharpier check .
```

The test project uses Testcontainers for SQL/Redis integration coverage, so
Docker must be available when running the complete test suite.

## Local services

Start the local infrastructure:

```bash
docker compose up -d
docker compose ps
```

Inspect a dependency when it is unhealthy:

```bash
docker compose logs sqlserver
docker compose logs redis
docker compose logs kafka
docker compose logs azurite
docker compose logs minio
docker compose logs minio-init
docker compose logs audit-publisher
```

Stop the environment without removing data:

```bash
docker compose down
```

Reset local SQL, Kafka, Azurite, and MinIO data:

```bash
docker compose down -v
```

Resetting volumes is destructive. Re-run the migration step after restarting the
infrastructure.

## Database migrations

Apply migrations:

```bash
dotnet tool run dotnet-ef database update \
  --project src/Okidoki.Infrastructure/Okidoki.Infrastructure.csproj \
  --startup-project src/Okidoki.Api/Okidoki.Api.csproj \
  --context AppDbContext
```

The `justfile` provides equivalent project/startup shortcuts:

```bash
just ef migrations add <MigrationName>
just ef database update
```

Treat migrations as deployment artifacts. Stop or sequence multi-instance
rollouts according to the migration's compatibility requirements; do not assume
every schema change is rolling-safe.

## Run the application

Run the API:

```bash
dotnet run --project src/Okidoki.Api/Okidoki.Api.csproj
```

The default development URL is <http://localhost:5525>.

Run the audit publisher directly when it is not managed by Docker Compose:

```bash
dotnet run --project src/Okidoki.Audit.Publisher
```

The audit publisher is a separate process. Its startup checks S3/R2 access, SQL
connectivity, the audit outbox table, and lifecycle configuration before it
claims work.

## System administrator role

The `Administrator` role is a system role, not a guild role, and has no public
grant endpoint. Grant or revoke it with controlled operator access:

```bash
dotnet run --project src/Okidoki.Api -- system-role grant <user-id>
dotnet run --project src/Okidoki.Api -- system-role revoke <user-id>
```

The ID must be a positive `long`. The command is idempotent and records
`system.role.grant` or `system.role.revoke` in the transactional audit outbox.
It requires `ConnectionStrings:AppDb`, `Audit:Environment`, `Audit:Region`, and
`AppConfig:InstanceId`.

The authorization policy reads the user's current SQL role assignment on every
request. Revocation therefore affects an existing unexpired bearer token; there
is no need to wait for a token refresh or Redis update.

## Guild-authorization snapshot rebuild

Rebuild one guild or all guild snapshots:

```bash
dotnet run --project src/Okidoki.Api -- \
  rebuild-guild-authorization guild <positive-guild-id>

dotnet run --project src/Okidoki.Api -- \
  rebuild-guild-authorization all
```

The command requires `ConnectionStrings:AppDb`,
`ConnectionStrings:Redis`, and `GuildAuthorizationRedis:KeyPrefix`. It queues
refreshes and processes the selected range through the same SQL lock, version
fencing, and Redis publication logic as the background processor.

For recovery:

1. Switch every API instance to SQL authorization.
2. Stop or reconfigure every snapshot publisher so it writes to the same Redis
   database and key prefix as the command.
3. Run the full rebuild with an appropriate prefix.
4. Verify processing completion, the remaining outbox backlog, and snapshot
   integrity.
5. Switch authorization back to Redis only after verification.

Exit code `0` means the selected rebuild entries were processed. It does not
prove that later mutations have published or that Redis will retain the data.
See the [Redis component guide](src/Okidoki.Redis/README.md) for consistency and
rollout details.

## Audit archive operations

Initialize or ensure a configured audit bucket:

```bash
dotnet run --project src/Okidoki.Audit.Publisher -- init-bucket
```

Query one configured regional archive:

```bash
dotnet run --project src/Okidoki.Audit.Publisher -- query \
  --from 2026-09-01T00:00:00Z \
  --to 2026-12-01T00:00:00Z \
  --action guild.member.kick \
  --limit 100
```

Supported filters are `--actor-id`, `--action`, `--target-kind`, `--target-id`,
`--outcome`, `--from`, `--to`, `--before-id`, and `--limit`. Results are JSON
Lines in newest-first order. The default limit is 50, and the store enforces a
maximum of 500.

Query mode needs the regional S3/R2 endpoint, bucket, prefix, and read
permissions, but not SQL. Run it separately for every region when investigating
an event across regions. See the
[audit publisher guide](src/Okidoki.Audit.Publisher/README.md) for required
configuration and permissions.

## Multi-instance operation

All API instances sharing a deployment must agree on:

- SQL and the selected Redis database/key prefix.
- ASP.NET Data Protection application name and a shared, protected key-ring
  path when `AppConfig:RequireSharedAuthentication` is enabled.
- Audit environment, with a distinct valid regional configuration where
  required.
- A globally unique `AppConfig:InstanceId` for every concurrently running
  process.
- Stable Kafka and Redis connectivity for real-time behavior.
- The selected image-storage provider and access configuration.

Identity bearer tokens are protected opaque tokens, not JWTs. A shared database
alone is not enough: every API replica must use the same Data Protection
application name and key ring.

Kafka uses a distinct consumer group per API instance, so each instance receives
broadcast events and forwards them only to its locally connected SignalR
clients. There is intentionally no Redis SignalR backplane.

Redis, Kafka, or outbox failures must be surfaced operationally. Do not replace
required multi-instance dependencies with a silent local fallback.

## Monitoring and recovery

Monitor at least:

- `okidoki.audit.outbox.pending`
- `okidoki.audit.outbox.oldest_age_seconds`
- `okidoki.audit.outbox.quarantined`
- `guild_authorization.outbox.pending`
- `guild_authorization.outbox.oldest_age`
- `guild_authorization.outbox.sample_age`
- `guild_authorization.outbox.worker_attempt_age`
- `guild_authorization.snapshot.missing`
- Redis heartbeat/presence sweep failures and Kafka consumer lag

A missing or stale gauge is an alerting condition, not evidence of an empty
queue. Audit quarantine records remain in SQL and require operator
investigation; do not delete them automatically.

For regional audit failures, verify SQL connectivity, bucket access, publisher
credentials, lifecycle configuration, and the outbox backlog. A failed batch
can be retried safely after correcting the cause because object uploads use a
stable batch ID. Long-term unresolved payloads remain isolated in quarantine so
newer entries can continue.

## Configuration and secrets

Keep credentials in user secrets, environment variables, or the deployment
secret store. Do not commit `.env`, SQL passwords, Redis credentials, S3/R2 keys,
or Data Protection material.

Environment variables use double underscores for nested .NET configuration.
Examples:

```text
ConnectionStrings__AppDb
ConnectionStrings__Redis
ImageStorage__Provider
ImageStorage__R2__SecretAccessKey
Audit__S3__ServiceUrl
Audit__S3__SecretAccessKey
```

Image provider details are documented in the
[storage guide](src/Okidoki.Infrastructure/Storage/README.md).
