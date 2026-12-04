using Microsoft.EntityFrameworkCore;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Repositories;

public sealed class GuildRoleRepository(AppDbContext context) : IGuildRoleRepository
{
    public Task<long?> GetRoleGuildIdAsync(long roleId, CancellationToken ct) =>
        context.GuildRoles.Where(x => x.Id == roleId).Select(x => (long?)x.GuildId).SingleOrDefaultAsync(ct);

    public async Task<GuildHierarchyState?> LoadHierarchyAsync(long guildId, long actorId, long? targetId, long? affectedRoleId, CancellationToken ct)
    {
        var owner = await context.Guilds.Where(x => x.Id == guildId).Select(x => (long?)x.OwnerId).SingleOrDefaultAsync(ct);
        if (owner is null)
            return null;
        var roles = await context.GuildRoles.Where(x => x.GuildId == guildId)
            .OrderByDescending(x => x.Priority).ThenBy(x => x.Id).ToListAsync(ct);
        var members = await context.GuildUsers.Include(x => x.Roles)
            .Where(x => x.GuildId == guildId && (x.UserId == actorId || x.UserId == targetId
                || (affectedRoleId != null && x.Roles.Any(role => role.Id == affectedRoleId))))
            .ToListAsync(ct);
        return new(owner.Value, roles, members);
    }

    public async Task AddRoleAsync(GuildRole role, CancellationToken ct)
    {
        await context.GuildRoles.Where(x => x.GuildId == role.GuildId && !x.IsEveryone)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Priority, x => x.Priority + 1), ct);
        context.GuildRoles.Add(role);
        await SaveAssignmentAsync(role.GuildId, ct);
    }

    public async Task RemoveRoleAsync(GuildRole role, CancellationToken ct)
    {
        context.GuildRoles.Remove(role);
        await SaveAssignmentAsync(role.GuildId, ct);
    }

    public async Task SaveAssignmentAsync(long guildId, CancellationToken ct)
    {
        context.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage { GuildId = guildId, CreatedAtUtc = DateTime.UtcNow });
        await context.SaveChangesAsync(ct);
    }

    public Task SaveOrderAsync(CancellationToken ct) => context.SaveChangesAsync(ct);
}
