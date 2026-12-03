# Guild Membership Verification Plan

Do not duplicate scenarios from
[GuildRoleHierarchyTests](../tests/Okidoki.Api.Tests/Tests/Integration/Guilds/GuildRoleHierarchyTests.cs).
Run the existing hierarchy and concurrency cases first, then add or verify the
following coverage.

## Hierarchy and member removal

- **Policy without EF:** an owner can remove another member but not itself.
  `Administrator` does not bypass the target hierarchy. A moderator with
  `KickUser` can remove only a member with a lower priority. Also verify a
  permission inherited from `everyone`, a missing target, and an actor who is
  no longer a member.
- **SQL and concurrency:** retain
  `KickRechecksPermissionsAfterWaitingForGuildMutation`. Add a target promotion
  while the mutation waits for the lock and concurrent kick/leave operations
  for the same member. Only one operation should report that the member was
  removed.
- **Atomicity:** denial and rollback must not change membership, role
  assignments, or the outbox. Success removes the membership and adds exactly
  one guild refresh entry.
- **After commit:** verify that the local cache and SignalR are updated once
  after success and never after denial or a failed commit.
- **HTTP and role regression:** denial remains 404 and success remains 204.
  An owner cannot leave the guild. Re-check role creation, movement, and
  deletion, including `everyone` protection and restrictions on changing the
  actor's own roles.

For hierarchy guards, verify that the handler persists entities supplied by
`IExecutionContext.Data` without re-querying them. A validation failure after a
guard succeeds and cancellation before save must release the lock without
adding an outbox entry. Reassigning the same role and moving a role to its
current position must not add refresh entries.

## Joining through invitations

- Two different users accept the code with its final available use. Exactly one
  membership, one use increment, one outbox entry, and one notification are
  created. The second user is denied. With `MaxUses = null`, both can join.
- Two concurrent requests from the same user return the guild. Retrying after
  the limit is exhausted still returns the guild to an existing member if the
  code has not expired, without incrementing the count or repeating cache and
  SignalR updates.
- A code that expires while waiting for the lock does not create membership. A
  save failure after incrementing `Uses` rolls back the count, membership, and
  outbox. A post-commit notification failure does not roll back any persisted
  change.
- **Separate stage: `AllowOnInvite`.** Anonymous registration validates the
  invitation before account creation, and a later join failure is ignored.
  Joining atomically does not make registration atomic. The target test runs
  two registrations against the final available use; only one creates an
  account and receives a token.
