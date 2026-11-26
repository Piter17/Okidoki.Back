using IdGen;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;
using Okidoki.App.Exceptions;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class GuildRoleHandler(
    IGuildRepository guildRepository,
    IOnlineCache onlineCache,
    IIdGenerator<long> idGenerator,
    IExecutionContext executionContext,
    IUserContext userContext)
    : ICommandHandler<CreateGuildRoleCommand, GuildRoleDto>,
      ICommandHandler<RemoveGuildRoleCommand, bool>,
      ICommandHandler<AssignGuildRoleCommand, bool>,
      ICommandHandler<UnassignGuildRoleCommand, bool>,
      ICommandHandler<MoveGuildRoleCommand, bool>
{
    public async Task<GuildRoleDto> HandleAsync(CreateGuildRoleCommand command, CancellationToken cancellationToken = default)
    {
        var role = new GuildRole
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            Name = command.Name,
            Permissions = command.Permissions,
            UsersMembership = [],
        };
        if (!await guildRepository.AddRoleAsync(role, userContext.UserId, cancellationToken))
            throw new GuildPermissionDeniedException(GuildPermissions.Administrator);
        onlineCache.AddRole(role);
        return GuildMapper.ToDto(role);
    }

    public async Task<bool> HandleAsync(RemoveGuildRoleCommand command, CancellationToken cancellationToken = default)
    {
        var guildId = executionContext.Data.Get<ResolvedGuildRole>().GuildId;
        if (guildId is null)
            return false;

        var result = await guildRepository.RemoveRoleAsync(guildId.Value, command.RoleId, userContext.UserId, cancellationToken);
        if (result)
            onlineCache.RemoveRole(guildId.Value, command.RoleId);
        return result;
    }

    public async Task<bool> HandleAsync(AssignGuildRoleCommand command, CancellationToken cancellationToken = default)
    {
        var authorizedGuildId = executionContext.Data.Get<ResolvedGuildRole>().GuildId;
        if (authorizedGuildId is null)
            return false;

        var guildId = await guildRepository.AssignRoleAsync(authorizedGuildId.Value, command.UserId, command.RoleId, userContext.UserId, cancellationToken);
        if (guildId is null)
            return false;
        if (!onlineCache.AddUserToRole(guildId.Value, command.RoleId, command.UserId))
            await onlineCache.InitGuildAsync(await guildRepository.GetCacheAsync(guildId.Value, cancellationToken));
        return true;
    }

    public async Task<bool> HandleAsync(UnassignGuildRoleCommand command, CancellationToken cancellationToken = default)
    {
        var authorizedGuildId = executionContext.Data.Get<ResolvedGuildRole>().GuildId;
        if (authorizedGuildId is null)
            return false;

        var guildId = await guildRepository.UnassignRoleAsync(authorizedGuildId.Value, command.UserId, command.RoleId, userContext.UserId, cancellationToken);
        if (guildId is null)
            return false;
        if (!onlineCache.RemoveUserFromRole(guildId.Value, command.RoleId, command.UserId))
            await onlineCache.InitGuildAsync(await guildRepository.GetCacheAsync(guildId.Value, cancellationToken));
        return true;
    }

    public async Task<bool> HandleAsync(MoveGuildRoleCommand command, CancellationToken cancellationToken = default)
    {
        var guildId = executionContext.Data.Get<ResolvedGuildRole>().GuildId;
        return guildId is not null && await guildRepository.MoveRoleAsync(
            guildId.Value, command.RoleId, command.BelowRoleId, userContext.UserId, cancellationToken);
    }
}
