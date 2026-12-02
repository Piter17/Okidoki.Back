# Okidoki Backend

Okidoki is a .NET backend for a real-time community chat application. It
provides accounts, friends, guilds, channels, messages, role-based guild
authorization, image uploads, presence, and administrative audit access.

## Architecture

The solution uses:

- ASP.NET Core and OpenAPI/Scalar for the HTTP API.
- ASP.NET Core Identity with opaque bearer tokens.
- SignalR for real-time client connections.
- SQL Server as the authoritative data store and transactional outbox store.
- Redis for user presence and optional guild-authorization snapshots.
- Kafka for broadcasting real-time events to every API instance.
- Azure Blob Storage or Cloudflare R2 for user and guild images.
- S3-compatible storage for compressed regional audit archives.

The main solution is `Okidoki.Srv.slnx`.

| Project | Responsibility |
| --- | --- |
| `src/Okidoki.Api` | HTTP API, SignalR, authentication, and operator commands |
| `src/Okidoki.App` | Application commands, queries, services, and contracts |
| `src/Okidoki.Domain` | Domain entities and shared authorization definitions |
| `src/Okidoki.Infrastructure` | SQL persistence, audit storage, real-time infrastructure, and image storage |
| `src/Okidoki.Kafka` | Kafka event transport and transactional real-time outbox |
| `src/Okidoki.Redis` | Presence and guild-authorization snapshot integration |
| `src/Okidoki.Audit.Publisher` | Regional audit outbox worker and archive query command |
| `tests/Okidoki.Api.Tests` | Unit, component, contract, and integration tests |

## Start developing

Read [installation.md](installation.md) for the complete local setup:
prerequisites, `.env`, Docker services, migrations, and API startup.

For routine development and production-oriented commands, read
[instructions.md](instructions.md).

Development endpoints in the default local configuration include:

- API documentation: <http://localhost:5525/scalar/v1>
- OpenAPI document: <http://localhost:5525/openapi/v1.json>
- SignalR hub: `http://localhost:5525/hubs/realtime`

## Component documentation

- [Audit publisher](src/Okidoki.Audit.Publisher/README.md)
- [Image storage](src/Okidoki.Infrastructure/Storage/README.md)
- [Guild authorization and Redis](src/Okidoki.Redis/README.md)

## Development roadmap

Outstanding work, verification scenarios, and implementation status belong in
[devroadmap](devroadmap/README.md). These documents are planning material rather
than deployment instructions.

## License

See [LICENSE](LICENSE).
