# Guild authorization, Redis and outbox

## Architecture and authorization

SQL is the authoritative store for guilds, memberships, owners and roles.
Redis holds derived authorization snapshots; it is not the source of truth.

Guild endpoints dispatch commands and queries through LiteBus. Guild-scoped
operations use `GuildAdministrativeGuard`; role-scoped operations use
`GuildRoleGuard`, which resolves the role's guild from SQL. A missing role is
handled as not found. Guild permission checks with `None` mean membership is
required, not anonymous access. Invitation acceptance is shared with anonymous
registration through `GuildInvitationService`.

For channel operations, [`GuildChannelGuard`](../Okidoki.App/Infrastructure/Guards/GuildQueryGuard.cs)
reads the required flags from `RequiresPermissionAttribute`, resolves the
channel's guild using the in-process `IOnlineCache`, and delegates to
`IGuildAuthorizationService`. An unknown channel is denied. A missing
permission attribute is an error. The same authorization service is used by
the guild and role guards. HTTP authorization denials return 404; authentication
challenges and server errors retain their own status codes.
Sending, editing and deleting messages require `SendMessages`; editing or
deleting also requires the user to be the author and the message to belong to
the authorized channel. `GuildMessageGuard` loads the message once and shares
it with the handler through the LiteBus execution context.

For SignalR message additions, edits, deletions and typing events,
[`SignalRRealTimeNotifier`](../Okidoki.Api/Hubs/SignalRRealTimeNotifier.cs)
filters candidate channel members by `ReadContent` using the same authorization
rules and data source as HTTP. The SQL source loads the guild's memberships
and roles in a batch; the Redis source reads one snapshot per event. Other
guild-wide events are not filtered by this permission.
The `Typing` hub method also requires the sender to have `SendMessages` in
the channel's guild. When Redis authorization is enabled, both checks use
Redis and are subject to snapshot publication lag.

The `SendMessage` hub method dispatches the same guarded command as the HTTP
endpoint. A hub filter provides the authenticated user ID for each invocation,
including the LiteBus dispatch scope; callers receive the saved message. Invoke
it as `connection.invoke("SendMessage", channelId, content)`. Authorized readers
receive the existing `AddMessage` notification.

The candidate list and channel-to-guild mapping come from the local cache.
An outdated list can omit eligible recipients, but each candidate must also
pass the selected authorization source. Redis publication lag can still allow
a recently revoked user to receive events until the snapshot is updated.
If authorization data cannot be read, the notification fails without sending
to any recipient; it does not fall back to unfiltered delivery. Message
changes are saved before notification, so an error returned to the caller does
not imply that the message change was rolled back.

`IGuildChannelOperation` carries a channel ID. `IGuildMessageOperation` extends
it with the ID of an existing message; sending a new message is only a channel
operation. `IGuildAdministrativeOperation` carries a guild ID and is checked
by `GuildAdministrativeGuard`. `IGuildRoleOperation` carries a role ID and is
checked by `GuildHierarchyGuard` for role mutations. The guard checks the current
SQL hierarchy under the guild lock and passes the tracked role, member or role order
to the command handler via `IExecutionContext.Data`. Kick and leave pass the
tracked membership the same way. The handler commits before updating cache or notifying clients.

[`GuildAuthorizationService`](../Okidoki.App/Services/GuildAuthorizationService.cs)
applies the same rules for both data sources:

1. The user must be a guild member, including when the user is the owner.
2. The owner and members with `Administrator` are allowed without a
   permission-bit check.
3. For other members, permissions of the guild's `everyone` role are combined
   with those of explicitly assigned roles using bitwise OR; every requested
   permission bit must be present.

`everyone` is implicit for all guild members, including existing members who
previously had it removed. It is not stored in the membership-role table.
The role is identified by `IsEveryone` in the role DTO and cannot be deleted,
assigned or unassigned through the role API; those operations return 404.
Its name is reserved for new roles. The local role cache's `Users` contains
only explicit assignments; use the guild's user list for `everyone`.
There is currently no API for changing the permissions of `everyone`.

Role DTOs expose a `Priority` and guild roles are returned from highest to
lowest. `everyone` has priority zero; new roles are inserted immediately
above it. Existing roles receive a deterministic order by ID during migration.
`PUT /api/guilds/roles/{roleId}/position` moves a role immediately below
`belowRoleId`; use `null` to move it to the top. The field is required; omitting
it returns 400. An unknown, deleted, cross-guild or `everyone` anchor is
rejected with 404, leaving the order unchanged.
Reordering compacts priorities, so gaps left by deleted roles are harmless.

Role creation, deletion, assignment, reordering and membership changes take a
transaction-scoped per-guild SQL application lock. Kick and role mutations
recheck the actor's current SQL permissions and hierarchy under that lock;
Redis snapshots do not contain role priorities, and reordering does not enqueue
a snapshot refresh. Redis snapshot lag does not authorize these operations.
Owners may manage other members and roles regardless of priority, but cannot
be kicked or have their roles changed by others. Other actors must rank strictly
above their target and can manage only roles below their own highest role. Administrators
may change their own roles below their highest, but cannot remove the highest
or grant themselves an equal or higher role. Reordering cannot move a role to
or above the actor's highest role. A role cannot be deleted if that would
remove it from a member the actor cannot manage. Banning is not implemented.

Creating invitations requires `CreateInvitation`; creating, removing,
assigning and unassigning roles require `Administrator`. Updating the guild
name or image requires `ManageProfile`; an unknown guild is denied by the
guard before the profile handler runs. The guild for an existing role is
resolved from SQL before checking the actor's permission.
An administrator may not kick the owner. Banning is not implemented; its
future implementation must also protect the owner.

`GuildAuthorizationService` selects the data source by requested flags:

- `ReadContent`, `SendMessages`, `SendAttachments` and `PingEveryone` use
  Redis when Redis authorization is enabled, otherwise SQL.
- `KickUser`, `BanUser`, `CreateChannels`, `RemoveChannels`,
  `CreateInvitation`, `Administrator`, `ManageProfile`, unknown future flags
  and `None` always use SQL. A request mixing cached and SQL flags is checked entirely against
  SQL. For cached permissions, the administrator flag is also read from the
  selected snapshot and is subject to publication lag.

[`SqlGuildAuthorizationDataSource`](../Okidoki.App/Services/SqlGuildAuthorizationDataSource.cs)
reads membership and roles from SQL without EF tracking;
[`RedisGuildAuthorizationDataSource`](RedisGuildAuthorizationDataSource.cs)
reads the published snapshot. A non-member or missing permission results in a
denial. A missing, invalid or unreadable Redis snapshot is an error, not a
denial or SQL fallback; the API's unhandled-exception handler returns HTTP 500
for that failure.

For operations other than role mutations and kicks, SQL authorization checks
and subsequent mutations are not necessarily in one transaction. A concurrent
revocation can therefore occur between the check and the action. The flag routing applies
only where the authorization service is actually called; it does not add
authorization to other operations. Ban and owner transfer are not implemented.

The local channel-to-guild cache is still required even when authorization
reads use Redis. It is initialized from SQL on startup and updated by the
instance handling a change. Redis authorization snapshots do not synchronize
channel mappings between API instances; multi-instance behavior must be
addressed separately.

On channel deletion the guard loads the channel by both guild ID and channel ID.
The handler uses that tracked entity from `IExecutionContext.Data`; it does not
reload the guild. Channel cache updates and channel/profile notifications run
only after the unit of work saves the SQL changes.

## Redis snapshots and consistency

Each guild snapshot contains its ID, owner ID, member IDs, implicit `everyone`
permissions and explicit role permission flags with role member IDs. Old
snapshots lacking `EveryonePermissions` are rejected, not treated as empty.
[`RedisGuildAuthorizationStore`](RedisGuildAuthorizationStore.cs)
stores the serialized snapshot and a version in a Redis hash under
`<KeyPrefix>:authorization:guild:v1:<GuildId>`. A Lua script atomically accepts
only a strictly newer version. Deleting a snapshot writes an empty payload with
a version (a tombstone), preventing an older write from restoring it.

Publication is asynchronous and **eventually consistent**. A committed SQL
change can leave Redis temporarily stale: new access may be denied, and revoked
access may still be allowed until publication. There is no enforced maximum
delay. A Redis outage or blocked outbox can extend this period indefinitely;
selecting Redis authorization is therefore an explicit operational trade-off.

## SQL outbox and publisher

[`GuildRepository`](../Okidoki.Infrastructure/Repositories/GuildRepository.cs)
queues refreshes in the same SQL save as guild creation, membership
addition/removal, role creation/removal and role assignment/unassignment.
Messages are queued even when the publisher is disabled. The outbox migration
creates the table and snapshot version sequence and queues existing guilds once.
Apply the migration before using this version of the API, even if Redis is
disabled.

The [processor](GuildAuthorizationOutboxProcessor.cs) serializes processing
across instances with a SQL application lock. For each queued guild it reads
current SQL state, obtains a version from the SQL sequence, writes a snapshot
or tombstone to Redis, then removes the outbox entry and commits. A failed
write keeps the message for retry; the worker logs failures and retries after
five seconds. A persistently failing message blocks later messages. Redis and
SQL are not committed atomically, so version fencing and retry protect against
out-of-order publication.

## Configuration and rollout

`GuildAuthorizationRedis:Enabled` controls the outbox publisher.
`GuildAuthorizationRedis:AuthorizationEnabled` controls authorization reads.
With authorization disabled (the default), SQL remains the source of
authorization decisions. Enabling Redis authorization requires the publisher
to be enabled and selects Redis for the cache-eligible permissions above;
administrative permissions still use SQL. The same membership, owner, and permission rules
are applied regardless of whether the data comes from SQL or Redis. This
service is used by `GuildChannelGuard` and other guild permission checks.

Redis authorization is eventually consistent: a committed SQL change may take
time to reach Redis. A missing snapshot or Redis read error fails the
authorization request; there is no SQL fallback. To avoid missing snapshots,
first apply the EF Core migrations and configure Redis, then enable the
publisher while leaving authorization disabled. Drain the initial outbox before
enabling Redis authorization:

- `GuildAuthorizationRedis:Enabled`: `true` to run the publisher (disabled by default).
- `GuildAuthorizationRedis:AuthorizationEnabled`: `true` to authorize cache-eligible permissions from Redis
  (disabled by default; requires `Enabled` to be `true`).
- `GuildAuthorizationRedis:KeyPrefix`: a non-empty namespace for the deployment.
- `ConnectionStrings:Redis`: a StackExchange.Redis connection string, supplied
  through the application's normal secret configuration.

All instances sharing the same SQL database must use the same Redis database and
key prefix. The default configuration leaves both publisher and Redis
authorization disabled. Keep secrets such as the Redis connection string in
the deployment's secret configuration, not in source control.

### Upgrade to implicit `everyone`

This is not a rolling-compatible database change. Stop all old API instances
and publishers before migrating. The migration requires exactly one role named
`everyone` (case-sensitive, with no trailing spaces) per guild; it fails
transactionally if a role is missing or ambiguous. Resolve such data manually
before retrying, preserving the intended permissions. It removes explicit
assignments and queues a refresh for every guild.

Start only the new version with Redis authorization disabled, and run the
full rebuild described below (using a new Redis prefix if the previous
snapshot population is uncertain). Verify completion and the outbox backlog
before enabling Redis authorization. Do not run old publishers against the
new schema or snapshots: they can publish incompatible data and consume
refresh entries. Rollback similarly requires stopping all instances, applying
the down migration, and rebuilding with the old publisher before enabling
Redis authorization.

## Manual snapshot rebuild

The administrative command uses the API's configuration and user secrets in
Development. Supply `ConnectionStrings:AppDb`, `ConnectionStrings:Redis`, and
`GuildAuthorizationRedis:KeyPrefix` for the target environment. Run from
`src/Okidoki.Api`:

```sh
dotnet run -- rebuild-guild-authorization all
dotnet run -- rebuild-guild-authorization guild 123
```

`all` enqueues one refresh for every existing guild. `guild` also accepts an ID
that no longer exists, so its stale snapshot can be replaced with a tombstone.
The command processes the existing outbox as well as the new entries, using the
same lock and version fencing as the publisher. It reports the number queued and
the number still pending in the inserted ID range. Concurrent inserts in that
range can make the latter count include unrelated entries.

Exit code `0` means the rebuild entries were processed; it does not guarantee
that later changes have been published or that Redis still retains the data.
Errors and Ctrl+C produce a nonzero exit code. The command waits for other
processors if they hold the outbox lock; interrupt it with Ctrl+C if necessary.
Already committed entries stay in the outbox until processed; rerunning the
command queues new refreshes. Invalid arguments produce exit code `2`.

Before a full recovery, switch authorization to SQL on every instance. If
snapshot integrity is uncertain or SQL has been restored to an older state,
stop or reconfigure **all** publishers to use the same new Redis database and
prefix as the command; mixed publisher targets can falsely report completion
while writing snapshots to different locations. Run the full rebuild, verify
its result and the remaining outbox backlog, and only then switch authorization
back to Redis. A new prefix avoids old versions and snapshots of deleted guilds;
the command does not delete the old namespace.

## Monitoring

The API emits .NET metrics from the `Okidoki.GuildAuthorization` meter:

| Metric | Meaning |
| --- | --- |
| `guild_authorization.outbox.pending` | Number of pending SQL outbox entries. |
| `guild_authorization.outbox.oldest_age` | Age in seconds of the oldest pending entry; zero when the sampled queue is empty. |
| `guild_authorization.outbox.sample_age` | Seconds since the last successful SQL sample. |
| `guild_authorization.outbox.worker_attempt_age` | Seconds since this instance's publisher last started an iteration. |
| `guild_authorization.outbox.published` | Entries published by this instance's worker; excludes the rebuild command. |
| `guild_authorization.outbox.errors` | Publisher processing failures. |
| `guild_authorization.outbox.sample_errors` | Failures to query outbox metrics. |
| `guild_authorization.snapshot.missing` | Authorization reads with no snapshot. |
| `guild_authorization.snapshot.read_errors` | Redis read or snapshot deserialization failures. |

Every API instance samples SQL independently every 30 seconds, even when the
publisher is disabled. A failed sample is logged and counted; the last sample
remains visible and its age increases. Before the first successful sample,
pending, oldest age, and sample age have no measurement. Worker attempt age
has no measurement until that instance's publisher runs. Missing or stale
measurements must be treated as an alert condition, not as an empty queue.

These are in-process metrics, not an exporter or alert service. Configure a
metrics collector to subscribe to this meter and alert on oldest age, stale or
absent samples, missing publisher activity when publishing is expected, and
error counter increases. Choose lag thresholds based on the acceptable delay
for revoking access. Queue gauges describe the shared SQL database: do not sum
them across instances. Counters are per instance. Sampling scans the outbox;
account for the query cost at the expected backlog and replica count.

Redis data loss after the queue is drained is not automatically detected or
reconciled. Direct database writes, mutation paths outside the guild repository,
and writes from older application versions may not enqueue refreshes. The command
and metrics do not address those ongoing synchronization gaps.

## Status and remaining work

Already implemented:

- Shared authorization rules and configurable SQL/Redis data sources.
- Transactional outbox for the repository mutations listed above, snapshot
  publishing with retries, version fencing and tombstones.
- Manual rebuild of one guild or all guilds, with progress and error reporting.
- In-process metrics for backlog, worker activity and snapshot failures.
- Integration coverage for snapshot versioning, retry, rollback, rebuild,
  monitoring and guard decisions before and after outbox publication. See
  [`GuildAuthorizationOutboxTests`](../../tests/Okidoki.Api.Tests/GuildAuthorizationOutboxTests.cs)
  and [`RedisGuildAuthorizationStoreTests`](../../tests/Okidoki.Api.Tests/RedisGuildAuthorizationStoreTests.cs).
  The guard test invokes the processor explicitly; it is not an end-to-end
  test of the production worker's background scheduling.

Before relying on Redis authorization in production:

- Connect a metrics collector and configure alerts; the application does not
  currently export metrics or deliver alerts itself. Define an acceptable lag
  and an incident response for a stale snapshot or blocked queue.
- Establish and exercise a recovery runbook. Loss or corruption of Redis data
  is not automatically detected or reconciled, and a drained outbox does not
  prove that Redis still contains valid snapshots.
- Ensure all authorization-related mutations, direct SQL maintenance and
  rolling-deployment versions reliably trigger refreshes. Periodic
  reconciliation or another recovery mechanism may be needed for changes
  outside the covered repository paths.
- Resolve or explicitly accept the per-instance `IOnlineCache`
  channel-to-guild synchronization limitation, and validate multi-instance
  behavior.
- Validate the rollout, recovery, monitoring and performance in the target
  environment. In particular, account for the per-instance outbox sampling
  query, single serialized publisher and head-of-line blocking.

For future development, every new operation that changes a guild's owner,
membership, role permissions or role assignments must enqueue an authorization
refresh transactionally with the SQL change. A guild deletion must likewise
queue a refresh so the publisher can write a tombstone. Do not rely on Redis
snapshots as a strongly consistent authorization source or silently fall back
to SQL on a missing or invalid snapshot.
