namespace Okidoki.App.Interfaces.Repositories;

public sealed record GuildHierarchyState(long OwnerId, List<GuildRole> Roles, List<GuildMembership> Members);

public interface IGuildRoleRepository
{
    Task<long?> GetRoleGuildIdAsync(long roleId, CancellationToken ct);
    Task<GuildHierarchyState?> LoadHierarchyAsync(long guildId, long actorId, long? targetId, long? affectedRoleId, CancellationToken ct);
    Task AddRoleAsync(GuildRole role, CancellationToken ct);
    Task RemoveRoleAsync(GuildRole role, CancellationToken ct);
    Task SaveAssignmentAsync(long guildId, CancellationToken ct);
    Task SaveOrderAsync(CancellationToken ct);
}
