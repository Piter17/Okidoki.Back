using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Redis;

public sealed class GuildAuthorizationOutboxProcessor(
    AppDbContext context,
    RedisGuildAuthorizationStore store)
{
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = 'Okidoki.GuildAuthorizationOutbox',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
            SELECT @result;
            """;
        var lockResult = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        if (lockResult == -1)
            return false;
        if (lockResult < 0)
            throw new InvalidOperationException($"Could not acquire the authorization outbox lock: {lockResult}.");

        var message = await context.GuildAuthorizationOutbox
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
            return false;

        var guild = await context.Guilds.AsNoTracking().AsSplitQuery()
            .Include(x => x.GuildUsers)
            .Include(x => x.Roles).ThenInclude(x => x.UsersMembership)
            .SingleOrDefaultAsync(x => x.Id == message.GuildId, cancellationToken);

        command.CommandText = "SELECT NEXT VALUE FOR [GuildAuthorizationSnapshotVersion]";
        var version = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
        bool applied;
        if (guild is null)
        {
            applied = await store.DeleteAsync(message.GuildId, version);
        }
        else
        {
            var snapshot = new GuildAuthorizationSnapshot(
                guild.Id,
                guild.OwnerId,
                [.. guild.GuildUsers.Select(x => x.UserId)],
                guild.Roles.Single(role => role.IsEveryone).Permissions,
                [.. guild.Roles.Where(role => !role.IsEveryone).Select(role => new GuildAuthorizationRole(
                    role.Id, role.Permissions, [.. role.UsersMembership.Select(x => x.UserId)]))]);
            applied = await store.SetAsync(snapshot, version);
        }

        if (!applied)
            throw new InvalidOperationException($"A newer authorization snapshot already exists for guild {message.GuildId}.");

        context.GuildAuthorizationOutbox.Remove(message);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
