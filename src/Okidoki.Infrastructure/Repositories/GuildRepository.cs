using System.Diagnostics.Contracts;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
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
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task<GuildInvitation?> GetInvitationAsync(string code, CancellationToken cancellationToken = default)
        => context.GuildInvitations
            .Include(x => x.Guild.GuildProfile)
            .Include(x => x.CreatedBy)
            .FirstOrDefaultAsync(x => x.Code == code && (x.ValidUntil == null || x.ValidUntil > DateTime.UtcNow), cancellationToken);

        public Task<GuildInvitation?> GetInvitationFullAsync(string code, CancellationToken cancellationToken = default)
        => context.GuildInvitations
            .Include(x => x.Guild.GuildProfile)
            .Include(x => x.Guild.GuildUsers)
            .Include(x => x.Guild.Roles)
            .Include(x => x.CreatedBy)
            .FirstOrDefaultAsync(x => x.Code == code && (x.ValidUntil == null || x.ValidUntil > DateTime.UtcNow), cancellationToken);

    public Task IncrementInvitationUsesAsync(long invitationId, CancellationToken cancellationToken = default)
        => context.GuildInvitations
            .Where(x => x.Id == invitationId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.Uses, x => x.Uses + 1),
                cancellationToken: cancellationToken);

    public async Task AddInvitationAsync(GuildInvitation invitation, CancellationToken cancellationToken = default)
    {
        await context.GuildInvitations.AddAsync(invitation, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task AddChannelAsync(GuildChannel channel, GuildEventLog eventLog, CancellationToken cancellationToken = default)
    {
        await context.GuildChannels.AddAsync(channel, cancellationToken);
        await context.GuildEventLogs.AddAsync(eventLog, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> RemoveChannelAsync(long guildId, long channelId, GuildEventLog eventLog, CancellationToken cancellationToken = default)
    {
        var channel = await context.GuildChannels
            .FirstOrDefaultAsync(x => x.Id == channelId && x.GuildId == guildId, cancellationToken);
        if (channel is null)
        {
            return false;
        }

        context.GuildChannels.Remove(channel);
        await context.GuildEventLogs.AddAsync(eventLog, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<long?> GetRoleGuildIdAsync(long roleId, CancellationToken cancellationToken = default)
        => context.GuildRoles
            .Where(role => role.Id == roleId)
            .Select(role => (long?)role.GuildId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> AddRoleAsync(GuildRole role, long actorId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(role.GuildId, cancellationToken);
        var state = await GetHierarchyAsync(role.GuildId, actorId, null, cancellationToken);
        if (state is null || !state.HasPermission(GuildPermissions.Administrator)
            || (!state.IsOwner && state.ActorPriority == 0))
            return false;
        await context.GuildRoles
            .Where(existing => existing.GuildId == role.GuildId && !existing.IsEveryone)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(existing => existing.Priority, existing => existing.Priority + 1),
                cancellationToken);
        role.Priority = 1;
        await context.GuildRoles.AddAsync(role, cancellationToken);
        EnqueueAuthorizationRefresh(role.GuildId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task AddMembershipAsync(GuildMembership membership, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(membership.GuildId, cancellationToken);
        await context.GuildUsers.AddAsync(membership, cancellationToken);
        EnqueueAuthorizationRefresh(membership.GuildId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> RemoveMembershipAsync(long guildId, long userId, GuildEventLog eventLog, CancellationToken cancellationToken = default)
    {
        if (eventLog.EventType is not (GuildEventType.UserKicked or GuildEventType.UserLeft))
            throw new ArgumentException("Expected a guild kick or leave event.", nameof(eventLog));
        await using var transaction = await LockGuildAsync(guildId, cancellationToken);
        var state = await GetHierarchyAsync(guildId, eventLog.CreatedById, userId, cancellationToken);
        if (state is null || userId == state.OwnerId)
            return false;
        if (eventLog.EventType == GuildEventType.UserKicked
            && (!state.HasPermission(GuildPermissions.KickUser)
                || userId == eventLog.CreatedById || !state.CanManageMember(userId)))
            return false;
        if (eventLog.EventType == GuildEventType.UserLeft && userId != eventLog.CreatedById)
            return false;
        var membership = await context.GuildUsers
            .Include(x => x.Roles)
            .FirstOrDefaultAsync(x => x.GuildId == guildId && x.UserId == userId, cancellationToken);
        if (membership is null)
        {
            return false;
        }

        membership.Roles.Clear();
        context.GuildUsers.Remove(membership);
        await context.GuildEventLogs.AddAsync(eventLog, cancellationToken);
        EnqueueAuthorizationRefresh(guildId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RemoveRoleAsync(long guildId, long roleId, long actorId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(guildId, cancellationToken);
        var state = await GetHierarchyAsync(guildId, actorId, null, cancellationToken);
        if (state is null || !state.HasPermission(GuildPermissions.Administrator) || !state.CanManageRole(roleId))
            return false;
        var role = await context.GuildRoles.FirstOrDefaultAsync(x => x.Id == roleId && x.GuildId == guildId && !x.IsEveryone, cancellationToken);
        if (role is null)
        {
            return false;
        }

        var members = await context.GuildUsers.AsNoTracking().Include(member => member.Roles)
            .Where(member => member.GuildId == guildId && member.Roles.Any(assigned => assigned.Id == roleId))
            .ToListAsync(cancellationToken);
        if (members.Any(member => !state.CanChangeMemberRole(member, roleId)))
            return false;

        context.GuildRoles.Remove(role);
        EnqueueAuthorizationRefresh(role.GuildId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<long?> AssignRoleAsync(long guildId, long userId, long roleId, long actorId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(guildId, cancellationToken);
        var state = await GetHierarchyAsync(guildId, actorId, userId, cancellationToken);
        if (state is null || !state.HasPermission(GuildPermissions.Administrator)
            || !state.CanChangeMemberRole(userId, roleId))
            return null;
        var role = await context.GuildRoles
            .FirstOrDefaultAsync(x => x.Id == roleId && x.GuildId == guildId && !x.IsEveryone, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var membership = await context.GuildUsers
            .Include(x => x.Roles)
            .FirstOrDefaultAsync(x => x.UserId == userId && x.GuildId == role.GuildId, cancellationToken);
        if (membership is null)
        {
            return null;
        }

        if (!membership.Roles.Any(x => x.Id == roleId))
        {
            membership.Roles.Add(role);
            EnqueueAuthorizationRefresh(membership.GuildId);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return membership.GuildId;
    }

    public async Task<long?> UnassignRoleAsync(long guildId, long userId, long roleId, long actorId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(guildId, cancellationToken);
        var state = await GetHierarchyAsync(guildId, actorId, userId, cancellationToken);
        if (state is null || !state.HasPermission(GuildPermissions.Administrator)
            || !state.CanChangeMemberRole(userId, roleId))
            return null;
        var membership = await context.GuildUsers
            .Include(x => x.Roles)
            .FirstOrDefaultAsync(x => x.GuildId == guildId && x.UserId == userId && x.Roles.Any(role => role.Id == roleId && !role.IsEveryone), cancellationToken);
        var role = membership?.Roles.FirstOrDefault(x => x.Id == roleId);
        if (role is null)
        {
            return null;
        }

        membership!.Roles.Remove(role);
        EnqueueAuthorizationRefresh(membership.GuildId);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return membership.GuildId;
    }

    public async Task<bool> MoveRoleAsync(long guildId, long roleId, long? belowRoleId, long actorId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockGuildAsync(guildId, cancellationToken);
        var state = await GetHierarchyAsync(guildId, actorId, null, cancellationToken);
        if (state is null || !state.HasPermission(GuildPermissions.Administrator) || !state.CanManageRole(roleId)
            || roleId == belowRoleId)
            return false;

        var roles = await context.GuildRoles.Where(role => role.GuildId == guildId)
            .OrderByDescending(role => role.Priority).ThenBy(role => role.Id).ToListAsync(cancellationToken);
        var role = roles.SingleOrDefault(role => role.Id == roleId && !role.IsEveryone);
        if (role is null)
            return false;
        roles.Remove(role);
        var index = 0;
        if (belowRoleId is not null)
        {
            index = roles.FindIndex(candidate => candidate.Id == belowRoleId && !candidate.IsEveryone);
            if (index < 0)
                return false;
            index++;
        }
        roles.Insert(index, role);
        if (!state.IsOwner)
        {
            var actorTopRole = state.Actor.Roles.MaxBy(candidate => candidate.Priority);
            if (actorTopRole is null || index <= roles.FindIndex(candidate => candidate.Id == actorTopRole.Id))
                return false;
        }

        for (var i = 0; i < roles.Count; i++)
            roles[i].Priority = roles.Count - i - 1;
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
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

    public async Task UpdateProfileAsync(GuildProfile profile, CancellationToken cancellationToken = default)
    {
        context.GuildProfiles.Update(profile);
        await context.SaveChangesAsync(cancellationToken);
    }

    private void EnqueueAuthorizationRefresh(long guildId)
    {
        context.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage
        {
            GuildId = guildId,
            CreatedAtUtc = DateTime.UtcNow,
        });
    }

    private async Task<GuildMutationLock> LockGuildAsync(long guildId, CancellationToken cancellationToken)
    {
        var existingTransaction = context.Database.CurrentTransaction;
        var transaction = existingTransaction ?? await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var resource = $"Okidoki.GuildMutation:{guildId}";
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = {resource},
                    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
                IF @result < 0
                    THROW 51001, 'Could not acquire the guild mutation lock.', 1;
                """, cancellationToken);
            return new GuildMutationLock(transaction, existingTransaction is null);
        }
        catch
        {
            if (existingTransaction is null)
                await transaction.DisposeAsync();
            throw;
        }
    }

    private async Task<GuildHierarchy?> GetHierarchyAsync(
        long guildId, long actorId, long? targetId, CancellationToken cancellationToken)
    {
        var ownerId = await context.Guilds.AsNoTracking().Where(guild => guild.Id == guildId)
            .Select(guild => (long?)guild.OwnerId).SingleOrDefaultAsync(cancellationToken);
        if (ownerId is null)
            return null;
        var roles = await context.GuildRoles.AsNoTracking()
            .Where(role => role.GuildId == guildId).ToListAsync(cancellationToken);
        var memberships = await context.GuildUsers.AsNoTracking().Include(member => member.Roles)
            .Where(member => member.GuildId == guildId && (member.UserId == actorId || member.UserId == targetId))
            .ToListAsync(cancellationToken);
        var actor = memberships.SingleOrDefault(member => member.UserId == actorId);
        return actor is null ? null : new GuildHierarchy(ownerId.Value, actor, memberships, roles);
    }

    private sealed record GuildHierarchy(
        long OwnerId, GuildMembership Actor, List<GuildMembership> Memberships, List<GuildRole> Roles)
    {
        public bool IsOwner => Actor.UserId == OwnerId;
        public int ActorPriority => HighestPriority(Actor);

        public bool HasPermission(GuildPermissions permission)
        {
            var permissions = Actor.Roles.Aggregate(
                Roles.Single(role => role.IsEveryone).Permissions,
                (current, role) => current | role.Permissions);
            return IsOwner || (permissions & GuildPermissions.Administrator) != 0
                || (permissions & permission) == permission;
        }

        public bool CanManageMember(long targetId)
        {
            var target = Memberships.SingleOrDefault(member => member.UserId == targetId);
            return target is not null && CanManageMember(target);
        }

        private bool CanManageMember(GuildMembership target) =>
            target.UserId != OwnerId && (IsOwner || ActorPriority > HighestPriority(target));

        public bool CanManageRole(long roleId, bool self = false)
        {
            var role = Roles.SingleOrDefault(role => role.Id == roleId);
            return role is not null && !role.IsEveryone
                && ((!self && IsOwner) || role.Priority < ActorPriority);
        }

        public bool CanChangeMemberRole(long targetId, long roleId)
        {
            var target = Memberships.SingleOrDefault(member => member.UserId == targetId);
            return target is not null && CanChangeMemberRole(target, roleId);
        }

        public bool CanChangeMemberRole(GuildMembership target, long roleId)
        {
            if (target.UserId == Actor.UserId)
                return CanManageRole(roleId, self: true);
            return CanManageMember(target) && CanManageRole(roleId);
        }

        private static int HighestPriority(GuildMembership membership) =>
            membership.Roles.Select(role => role.Priority).DefaultIfEmpty(0).Max();
    }

    private sealed class GuildMutationLock(IDbContextTransaction transaction, bool ownsTransaction) : IAsyncDisposable
    {
        public Task CommitAsync(CancellationToken cancellationToken) =>
            ownsTransaction ? transaction.CommitAsync(cancellationToken) : Task.CompletedTask;

        public ValueTask DisposeAsync() =>
            ownsTransaction ? transaction.DisposeAsync() : ValueTask.CompletedTask;
    }
}
