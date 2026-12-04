# Local Development Installation

## Overview

The API and audit pipeline need the following local services:

| Service | Purpose | Host port |
| --- | --- | ---: |
| SQL Server | Application data and transactional outboxes | 1433 |
| Redis | User presence and optional guild authorization snapshots | 6379 |
| Kafka | Real-time event broadcast between API instances | 9092 |
| Azurite | Local Azure Blob Storage replacement | 10000-10002 |
| MinIO | Local S3-compatible audit archive | 9000, 9001 |
| Audit publisher | Publishes SQL audit outbox entries to MinIO | - |

All services are defined in `docker-compose.yml`. `minio-init` is an additional
one-shot service which creates the audit bucket before the publisher starts. The
API starts on <http://localhost:5525>.

This document is the canonical local installation and startup guide. After
installation, use [instructions.md](instructions.md) for build, test, database,
operator, audit, and recovery commands.

## Prerequisites

Install:

1. **Git**
2. **.NET SDK 10.0**
3. **Docker Desktop**, with at least 4 GB of memory assigned to Docker

Verify the required commands:

```bash
git --version
dotnet --version
docker --version
docker compose version
```

The .NET version must be 10.0.x.

On Apple silicon, Docker Desktop must have Rosetta or equivalent x86_64
emulation enabled. The SQL Server container is explicitly configured for the
`linux/amd64` platform.

## 1. Clone the Repository

```bash
git clone https://github.com/Piter17/Okidoki.Back.git
cd Okidoki.Back
```

Run all remaining commands from the repository root.

## 2. Create the Docker Environment File

Copy the provided template:

```bash
cp .env.example .env
```

Open `.env` and replace all `ChangeMe...` values with development-only secrets:

```dotenv
MSSQL_SA_PASSWORD=YourStrong!Passw0rd
MINIO_ROOT_USER=YourGeneratedMinioUser
MINIO_ROOT_PASSWORD=YourGeneratedMinioPassword
MINIO_AUDIT_BUCKET=okidoki-audit-development
```

The SQL Server password must satisfy its password policy: use upper- and
lowercase letters, digits, a symbol, and at least eight characters.

The MinIO variables configure three local services:

| Variable | Purpose |
| --- | --- |
| `MINIO_ROOT_USER` | Local MinIO administrator name and the S3 access key used by `minio-init` and `audit-publisher`. |
| `MINIO_ROOT_PASSWORD` | Local MinIO administrator password and the S3 secret access key used by those same services. Use at least eight characters. |
| `MINIO_AUDIT_BUCKET` | Dedicated local bucket name for audit archives. Use the lowercase, DNS-style value from the example unless you intentionally choose another valid name. |

Generate separate random values for the two credentials:

```bash
openssl rand -hex 12
openssl rand -base64 24 | tr -d '\n'; printf '\n'
```

Copy the first output into `MINIO_ROOT_USER` and the second into
`MINIO_ROOT_PASSWORD`. Compose requires all three variables; MinIO, the publisher,
and the bucket initializer must receive the same local credentials. If an
existing `.env` already contains these keys, update their values instead of
adding duplicates.

The keys and safe development placeholders are tracked in `.env.example`. Real
credentials belong only in `.env`, which is ignored by Git and must not be
committed.

## 3. Restore .NET Dependencies and Tools

Restore NuGet packages:

```bash
dotnet restore Okidoki.Srv.slnx
```

Restore the repository-pinned tools, including `dotnet-ef`:

```bash
dotnet tool restore
```

## 4. Configure Local Secrets

The application reads developer-only connection strings from .NET user
secrets. Store the same SQL password that was placed in `.env`:

```bash
dotnet user-secrets set \
  --project src/Okidoki.Api/Okidoki.Api.csproj \
  "ConnectionStrings:AppDb" \
  "Server=localhost,1433;Database=Okidoki;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;MultipleActiveResultSets=true"
```

Replace `YourStrong!Passw0rd` in the command with the exact password from
`.env`.

Redis, Kafka, and Azurite are preconfigured for local development in
`appsettings.Development.json`; production R2 credentials are not required.
Optionally verify the saved secret names:

```bash
dotnet user-secrets list \
  --project src/Okidoki.Api/Okidoki.Api.csproj
```

Do not paste the output into tickets, logs, or chat because it contains
secrets.

## 5. Start Local Infrastructure

Start all required containers:

```bash
docker compose up -d
```

Check their status:

```bash
docker compose ps
```

SQL Server, Redis, Kafka, Azurite, MinIO, and the audit publisher should be
running. `minio-init` should have exited with code 0 after creating the bucket.
SQL Server can take several seconds to become ready. If a service is restarting
or exits, inspect its logs:

```bash
docker compose logs sqlserver
docker compose logs redis
docker compose logs kafka
docker compose logs azurite
docker compose logs minio
docker compose logs minio-init
docker compose logs audit-publisher
```

MinIO Console is available at <http://localhost:9001>. Sign in with the
`MINIO_ROOT_USER` and `MINIO_ROOT_PASSWORD` values from `.env`.

## 6. Apply Database Migrations

Create or update the local database:

```bash
dotnet tool run dotnet-ef database update \
  --project src/Okidoki.Infrastructure/Okidoki.Infrastructure.csproj \
  --startup-project src/Okidoki.Api/Okidoki.Api.csproj \
  --context AppDbContext
```

If `Server is not ready`, wait a few seconds and run the command again.
If login fails, make sure the SQL password in `.env` exactly matches the one
stored in the `ConnectionStrings:AppDb` user secret.

On a new volume, the publisher can restart briefly before migrations create the
`AuditOutbox` table. This is expected. After the migration command succeeds, it
starts claiming records automatically. Look for:

```text
Audit publisher is ready for environment development, region local
```

## 7. Start the API

Run:

```bash
dotnet run --project src/Okidoki.Api/Okidoki.Api.csproj
```

Wait for:

```text
Now listening on: http://localhost:5525
```

The application creates the Kafka topic `okidoki.realtime` automatically when
the broker is ready.

Available development endpoints:

- API documentation: <http://localhost:5525/scalar/v1>
- OpenAPI document: <http://localhost:5525/openapi/v1.json>
- SignalR hub: `http://localhost:5525/hubs/realtime`

Although `launchSettings.json` declares port 5088, the development endpoint in
`appsettings.Development.json` currently overrides it to port 5525.

## 8. Stop or Reset the Environment

Stop the API with `Ctrl+C`.

Stop the containers while keeping their data:

```bash
docker compose down
```

Delete all local SQL, Kafka, Azurite, and audit archive data and start from a
clean state:

```bash
docker compose down -v
```

After deleting the volumes, repeat the infrastructure startup and database
migration steps.

## Optional Verification

Build the solution:

```bash
dotnet build Okidoki.Srv.slnx
```

Run the test suite (Docker must be available for integration tests):

```bash
dotnet test Okidoki.Srv.slnx
```

Confirm the Kafka topic:

```bash
docker compose exec kafka \
  kafka-topics --bootstrap-server localhost:9092 --list
```

The output should include:

```text
okidoki.realtime
```

Confirm Redis:

```bash
docker compose exec redis redis-cli ping
```

Expected output:

```text
PONG
```

Confirm the audit publisher and bucket initialization:

```bash
docker compose ps minio minio-init audit-publisher
docker compose logs audit-publisher
```

`minio-init` should be exited with code 0, while `audit-publisher` should be
running. The publisher is required for audit durability: API writes remain in
the transactional SQL outbox until a publisher successfully uploads them.
One publisher replica is sufficient for the local `development/local` region.

## Troubleshooting

### `ConnectionStrings:AppDb must be configured`

The user secret was not created. Repeat step 4 and run the command from the
repository root.

### SQL login failure

The password in `.env` and `ConnectionStrings:AppDb` are different, or the
database volume was created with an older password. Make the values match.
To use a new SQL password with existing local data, stop the containers and
reset the volumes:

```bash
docker compose down -v
docker compose up -d
dotnet tool run dotnet-ef database update \
  --project src/Okidoki.Infrastructure/Okidoki.Infrastructure.csproj \
  --startup-project src/Okidoki.Api/Okidoki.Api.csproj \
  --context AppDbContext
```

This deletes the local database.

### Kafka topic or broker errors

Make sure the Kafka container is running:

```bash
docker compose ps kafka
docker compose logs kafka
```

The topic is initialized by the API before the Kafka consumer starts. Restart
the API after Kafka is ready.

### `MINIO_ROOT_PASSWORD must be set in .env`

Create the development MinIO variables shown in step 2. If `.env` already exists,
add each missing variable once rather than overwriting the SQL password.

### Audit publisher keeps restarting

Check the publisher log for the failed startup prerequisite:

```bash
docker compose logs audit-publisher
```

An `Invalid object name 'AuditOutbox'` error means the database migrations from
step 6 have not been applied yet. An S3 authentication or `HeadBucket` error
means MinIO credentials or the bucket initialization did not match. Never fix
that by copying production credentials into `.env`; regenerate the local MinIO
credentials and recreate the MinIO data volume if necessary.

### `The API version ... is not supported by Azurite`

Recreate the Azurite service so the `--skipApiVersionCheck` command from the
repository's Compose file is applied:

```bash
docker compose up -d --force-recreate azurite
```

### Port already in use

Stop the process or container using the conflicting port, or change the host
side of the corresponding port mapping in `docker-compose.yml`. Also update
the matching application configuration if a service port is changed.

### Apple silicon SQL Server will not start

Enable Rosetta/x86_64 emulation in Docker Desktop, then recreate the
container:

```bash
docker compose up -d --force-recreate sqlserver
```
