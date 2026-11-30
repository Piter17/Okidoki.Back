using Microsoft.EntityFrameworkCore;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Repositories;

public class GuildRepository(AppDbContext context) : IGuildRepository
{
    public IQueryable<Guild> GuildsForUser(long userId) =>
        context.GuildUsers
            .Where(x => x.UserId == userId)
            .Select(x => x.Guild);

    public async Task<IReadOnlyList<long>> GetIdsForUserAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        return await context.GuildUsers
            .Where(x => x.UserId == userId)
            .Select(x => x.GuildId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<User>> GetUserListAsync(long guildId, CancellationToken cancellationToken = default)
    {
        var entities = await context.GuildUsers
            .Where(x => x.GuildId == guildId)
            .Include(x => x.User)
            .Select(x => x.User)
            .AsNoTracking()
            .ToListAsync(cancellationToken: cancellationToken);

        return entities;
    }

    private IQueryable<Guild> GuildCacheQuery => context.Guilds
        .AsNoTracking()
        .AsSplitQuery()
        .Include(x => x.GuildUsers)
        .Include(x => x.Channels)
        .Include(x => x.Roles)
            .ThenInclude(x => x.UsersMembership);

    private static GuildCacheEntry ToCacheEntry(Guild guild) => new(
        guild.Id,
        [.. guild.GuildUsers.Select(x => x.UserId)],
        guild.Roles.ToDictionary(
            role => role.Id,
            role => new GuildRoleCacheEntry(role)),
        [.. guild.Channels.Select(x => x.Id)]);

    public async Task<HashSet<GuildCacheEntry>> GetCacheAsync(
        CancellationToken cancellationToken = default)
    {
        var guilds = await GuildCacheQuery.ToListAsync(cancellationToken);
        return [.. guilds.Select(ToCacheEntry)];
    }

    public async Task<GuildCacheEntry> GetCacheAsync(
        long guildId,
        CancellationToken cancellationToken = default)
    {
        var guild = await GuildCacheQuery
            .SingleAsync(x => x.Id == guildId, cancellationToken);

        return ToCacheEntry(guild);
    }

    public Task<bool> IsMemberAsync(long userId, long guildId, CancellationToken cancellationToken = default)
        => context.GuildUsers.AnyAsync(
            membership => membership.UserId == userId && membership.GuildId == guildId,
            cancellationToken);

    public Task<GuildMembership?> GetMembershipAsync(long userId, long guildId, CancellationToken cancellationToken = default)
        => context.GuildUsers
            .AsNoTracking()
            .Include(x => x.Roles)
            .Include(x => x.Guild).ThenInclude(guild => guild.Roles.Where(role => role.IsEveryone))
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                membership => membership.UserId == userId && membership.GuildId == guildId,
                cancellationToken);

    public async Task<IReadOnlyList<GuildMembership>> GetMembershipsAsync(long guildId, CancellationToken cancellationToken = default)
        => await context.GuildUsers
            .AsNoTracking()
            .Where(membership => membership.GuildId == guildId)
            .Include(membership => membership.Roles)
            .Include(membership => membership.Guild).ThenInclude(guild => guild.Roles.Where(role => role.IsEveryone))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public Task<Guild?> GetByIdAsync(long guildId, CancellationToken cancellationToken = default)
        => context.Guilds
            .Include(x => x.GuildProfile)
            .Include(x => x.Roles)
            .Include(x => x.Channels)
            .Include(x => x.GuildUsers)
            .ThenInclude(x => x.User)
            .FirstOrDefaultAsync(x => x.Id == guildId, cancellationToken);

    public async Task<List<GuildProfile>> GetForUserAsync(long userId, CancellationToken cancellationToken = default)
    {
        var profiles = await context.GuildUsers
            .Where(x => x.UserId == userId)
            .Select(x => new
            {
                Profile = x.Guild.GuildProfile,
                x.Guild.MainChannelId,
                GuildId = x.Guild.Id,
            })
            .OrderByDescending(x => x.GuildId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        foreach (var item in profiles)
        {
            item.Profile.MainChannelId = item.MainChannelId;
        }

        return profiles.ConvertAll(x => x.Profile);
    }

    public async Task AddAsync(Guild guild, CancellationToken cancellationToken = default)
    {
        await context.Guilds.AddAsync(guild, cancellationToken);
        EnqueueAuthorizationRefresh(guild.Id);
    }

    public async Task AddChannelAsync(GuildChannel channel, CancellationToken cancellationToken = default)
    {
        await context.GuildChannels.AddAsync(channel, cancellationToken);
    }

    public Task<GuildChannel?> GetChannelAsync(long guildId, long channelId, CancellationToken cancellationToken)
        => context.GuildChannels.SingleOrDefaultAsync(x => x.GuildId == guildId && x.Id == channelId, cancellationToken);

    public void RemoveChannel(GuildChannel channel) => context.GuildChannels.Remove(channel);

    public async Task AddMembershipAsync(GuildMembership membership, CancellationToken cancellationToken = default)
    {
        await context.GuildUsers.AddAsync(membership, cancellationToken);
        EnqueueAuthorizationRefresh(membership.GuildId);
    }

    public void RemoveMembership(GuildMembership membership)
    {
        membership.Roles.Clear();
        context.GuildUsers.Remove(membership);
        EnqueueAuthorizationRefresh(membership.GuildId);
    }

    public async Task<GuildProfile?> GetProfileAsync(long guildId, CancellationToken cancellationToken = default)
    {
        var guild = await context.Guilds.Include(x => x.GuildProfile)
            .FirstOrDefaultAsync(x => x.Id == guildId, cancellationToken);
        if (guild is null)
            return null;

        guild.GuildProfile.MainChannelId = guild.MainChannelId;
        return guild.GuildProfile;
    }

    private void EnqueueAuthorizationRefresh(long guildId)
    {
        context.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage
        {
            GuildId = guildId,
            CreatedAtUtc = DateTime.UtcNow,
        });
    }

}
