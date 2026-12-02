# Redis Authorization Roadmap

Architecture, configuration, and operator recovery procedures are maintained in
the [Redis component guide](../src/Okidoki.Redis/README.md) and
[instructions.md](../instructions.md).

## Implemented

- Shared guild authorization rules with configurable SQL and Redis data
  sources.
- Transactional outbox entries for covered guild, membership, role-permission,
  and role-assignment mutations.
- Snapshot publication with retries, version fencing, and tombstones.
- Manual rebuild of one guild or every guild with progress and error reporting.
- In-process metrics for queue backlog, publisher activity, and snapshot
  failures.
- Integration coverage for snapshot versioning, retry, rollback, rebuild,
  monitoring, and authorization decisions around publication.

The outbox guard test invokes the processor explicitly; it is not an end-to-end
test of the production hosted worker's scheduling.

## Before production use

- Connect a metrics collector and configure alerts. The application exposes
  the meter but does not export metrics or deliver alerts itself.
- Define the acceptable lag for permission revocation and an incident response
  for a stale snapshot or blocked queue.
- Establish and exercise a tested recovery runbook for Redis loss or corruption.
  A drained outbox does not prove that valid snapshots still exist.
- Ensure every authorization-related mutation, direct SQL maintenance path, and
  rolling-deployment version reliably queues a refresh.
- Add periodic reconciliation or another recovery mechanism if writes outside
  the covered repository paths cannot be excluded.
- Resolve or explicitly accept channel-to-guild cache synchronization between
  API instances.
- Validate rollout, recovery, monitoring, and performance in the target
  environment, including per-instance outbox sampling, the serialized
  publisher, and head-of-line blocking.

## Development invariant

Every new operation that changes a guild owner, membership, role permission,
or role assignment must enqueue an authorization refresh in the same SQL
transaction. Guild deletion must enqueue a refresh so the publisher can write a
tombstone.

Do not use Redis snapshots as a strongly consistent authorization source. Do
not silently fall back to SQL when a snapshot is missing or invalid.
