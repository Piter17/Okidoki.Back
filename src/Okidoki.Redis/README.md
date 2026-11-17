# Guild authorization outbox

The SQL database remains the source of authorization decisions. This outbox
publishes guild authorization snapshots to Redis asynchronously; it is not yet
safe to use those snapshots for authorization.

Apply the EF Core migrations and configure these settings to enable the publisher:

- `GuildAuthorizationRedis:Enabled`: `true` (disabled by default).
- `GuildAuthorizationRedis:KeyPrefix`: a non-empty namespace for the deployment.
- `ConnectionStrings:Redis`: a StackExchange.Redis connection string, supplied
  through the application's normal secret configuration.

All instances sharing the same SQL database must use the same Redis database and
key prefix. The migration queues existing guilds once. Guild repository writes
queue refreshes transactionally; a worker serializes processing across instances,
reads current SQL state, and retries failed publications. Publication is eventually
consistent, and a persistently failing message blocks subsequent messages. Messages
continue accumulating in SQL while the publisher is disabled.

Redis data loss after the queue is drained is not automatically reconciled. Direct
database writes and mutation paths outside the guild repository are not guaranteed
to enqueue refreshes; the same applies to writes from older application versions
during a rolling deployment. Restoring SQL to an older state while retaining newer Redis
versions also requires coordinated Redis cleanup or version recovery. Address these
gaps before switching authorization from SQL to Redis.
