using IdGen;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class GuildRoleHandler(
    IGuildRoleRepository roles, IGuildRepository guilds, IGuildMutationTransaction transaction,
    IOnlineCache cache, IIdGenerator<long> ids, IExecutionContext execution)
    : ICommandHandler<CreateGuildRoleCommand, GuildRoleDto>, ICommandHandler<RemoveGuildRoleCommand, bool>,
      ICommandHandler<AssignGuildRoleCommand, bool>, ICommandHandler<UnassignGuildRoleCommand, bool>,
      ICommandHandler<MoveGuildRoleCommand, bool>
{
    public async Task<GuildRoleDto> HandleAsync(CreateGuildRoleCommand command, CancellationToken ct = default)
    {
        var role = new GuildRole
        {
            Id = ids.CreateId(), GuildId = command.GuildId, Name = command.Name,
            Permissions = command.Permissions, Priority = 1, UsersMembership = [],
        };
        await roles.AddRoleAsync(role, ct);
        await transaction.CommitAsync(ct);
        cache.AddRole(role);
        return GuildMapper.ToDto(role);
    }

    public async Task<bool> HandleAsync(RemoveGuildRoleCommand command, CancellationToken ct = default)
    {
        var role = execution.Data.Get<GuildRole>();
        await roles.RemoveRoleAsync(role, ct);
        await transaction.CommitAsync(ct);
        cache.RemoveRole(role.GuildId, role.Id);
        return true;
    }

    public Task<bool> HandleAsync(AssignGuildRoleCommand command, CancellationToken ct = default)
        => ChangeAssignmentAsync(true, ct);

    public Task<bool> HandleAsync(UnassignGuildRoleCommand command, CancellationToken ct = default)
        => ChangeAssignmentAsync(false, ct);

    private async Task<bool> ChangeAssignmentAsync(bool assign, CancellationToken ct)
    {
        var (role, member) = execution.Data.Get<RoleAssignment>();
        if (assign && !member.Roles.Contains(role))
        {
            member.Roles.Add(role);
            await roles.SaveAssignmentAsync(role.GuildId, ct);
        }
        else if (!assign)
        {
            member.Roles.Remove(role);
            await roles.SaveAssignmentAsync(role.GuildId, ct);
        }
        await transaction.CommitAsync(ct);
        var updated = assign ? cache.AddUserToRole(role.GuildId, role.Id, member.UserId)
            : cache.RemoveUserFromRole(role.GuildId, role.Id, member.UserId);
        if (!updated)
            await cache.InitGuildAsync(await guilds.GetCacheAsync(role.GuildId, ct));
        return true;
    }

    public async Task<bool> HandleAsync(MoveGuildRoleCommand command, CancellationToken ct = default)
    {
        var order = execution.Data.Get<RoleOrder>().Roles;
        for (var i = 0; i < order.Count; i++)
            order[i].Priority = order.Count - i - 1;
        await roles.SaveOrderAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
