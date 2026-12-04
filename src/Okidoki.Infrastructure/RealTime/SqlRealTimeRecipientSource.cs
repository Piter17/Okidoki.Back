using Microsoft.EntityFrameworkCore;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.RealTime;

public sealed class SqlRealTimeRecipientSource(AppDbContext context) : IRealTimeRecipientSource
{
    public async Task<long?> GetGuildIdForChannelAsync(
        long channelId,
        CancellationToken cancellationToken = default)
    {
        return await context.GuildChannels
            .AsNoTracking()
            .Where(channel => channel.Id == channelId)
            .Select(channel => (long?)channel.GuildId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>> GetGuildMemberIdsAsync(
        long guildId,
        CancellationToken cancellationToken = default)
    {
        return await context.GuildUsers
            .AsNoTracking()
            .Where(member => member.GuildId == guildId)
            .OrderBy(member => member.UserId)
            .Select(member => member.UserId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<long>> GetKnownUserIdsAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var guildUserIds = await context.GuildUsers
            .AsNoTracking()
            .Where(member => context.GuildUsers
                .Any(own => own.UserId == userId && own.GuildId == member.GuildId))
            .Select(member => member.UserId)
            .ToListAsync(cancellationToken);

        var friendIds = await context.FriendRelations
            .AsNoTracking()
            .Where(relation => relation.UserAId == userId || relation.UserBId == userId)
            .Select(relation => relation.UserAId == userId
                ? relation.UserBId
                : relation.UserAId)
            .ToListAsync(cancellationToken);

        return guildUserIds
            .Concat(friendIds)
            .Append(userId)
            .Distinct()
            .Order()
            .ToArray();
    }
}
