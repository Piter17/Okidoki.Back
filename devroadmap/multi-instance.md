# Multi-instance Roadmap

This document tracks the remaining work and verification required for a safe
multi-instance deployment. The supported operating procedures and configuration
requirements are maintained in [instructions.md](../instructions.md).

## Current baseline

- SQL is authoritative for guilds, memberships, channels, relationships,
  roles, and transactional outboxes.
- Redis authorization snapshots are derived asynchronously and may lag SQL.
- `IUserPresence` uses expiring connection leases in Redis. Heartbeats renew
  active connections and a sweeper emits the offline transition after a process
  or connection failure.
- Real-time events are broadcast through Kafka to every API instance. Each
  instance delivers an event only to locally connected SignalR clients.
- State-changing real-time events use the SQL `KafkaOutbox`; typing and
  presence transitions are ephemeral.
- Audit events use the regional `AuditOutbox` pipeline described in the
  [audit publisher guide](../src/Okidoki.Audit.Publisher/README.md).

## Remaining deployment work

- [ ] Define and validate a deployment-level multi-instance mode. Incomplete or
      contradictory infrastructure configuration must fail startup rather than
      silently falling back to local behavior.
- [ ] Document the orchestration contract for SQL, Redis, Kafka, file storage,
      Data Protection, load balancing, and secrets.
- [ ] Define unique `InstanceId` allocation and safe reuse across scaling and
      rolling deployments.
- [ ] Make it explicit that a configuration flag does not detect the actual
      replica count; infrastructure and application configuration must agree.
- [ ] Define acceptable authorization revocation lag and the consequences of
      stale Redis snapshots for channels and notifications.
- [ ] Add readiness behavior, metrics, and alerts for Redis presence heartbeat
      and sweep, Kafka consumer-group lag, and `KafkaOutbox` age/count.
- [ ] Exercise key rotation and recovery for the shared Data Protection key
      ring.

## Consistency and authorization

- SQL remains the consistency boundary for membership and role changes.
- Redis authorization is optional for selected read-oriented permissions and
  is not a prerequisite for deploying multiple API instances.
- A missing or unreadable Redis snapshot must fail the authorization request;
  it must not silently fall back to SQL or permit unfiltered delivery.
- Administrative and hierarchy-sensitive decisions continue to read current SQL
  state.
- A guild mutation may occur concurrently with a non-role mutation that already
  passed an authorization check. Define whether stronger transaction coupling
  is required for additional operations.

## Audit publisher

- Publish audit outbox records from a dedicated worker rather than the API
  request path.
- Use a worker in each audit region and a dedicated private S3/R2 bucket per
  region.
- Keep 90-day lifecycle retention as the regional archive policy.
- Retain failed, unparseable, and over-attempt records in SQL quarantine until
  an operator investigates them.
- Verify concurrent workers, crash recovery, idempotent batch uploads, and
  lifecycle behavior in the target environment.

## Multi-instance verification

- [ ] Start at least two real API instances against shared SQL and Redis.
      Clients connected to different instances receive only events they are
      authorized to receive.
- [ ] Verify one user connected from multiple tabs/devices, concurrent
      connect/disconnect transitions, abrupt process termination, and offline
      lease expiry.
- [ ] Change membership and channels through one instance and verify access and
      recipients through another, including connectivity loss and restoration.
- [ ] Verify the selected Redis authorization lag policy separately from SQL
      authorization.
- [ ] Use a token issued by one replica on another; verify unique IDs,
      reconnect behavior, Redis failure, and rolling deployment behavior.
- [ ] Verify that invalid shared-configuration values are rejected and that
      the single-instance mode remains supported.
- [ ] Run two audit workers for one region and verify no duplicate outbox batch
      ownership during concurrent claims, restarts, and failures after upload.
- [ ] Verify 90-day lifecycle behavior and reading the same archive schema from
      multiple regional buckets.
