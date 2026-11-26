using IdGen;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class GuildMembershipHandler(
    IGuildRepository guildRepository,
    IGuildInvitationService guildService,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IIdGenerator<long> idGenerator,
    IUserContext userContext)
    : ICommandHandler<AcceptGuildInvitationCommand, GuildDto?>,
      ICommandHandler<LeaveGuildCommand, bool>,
      ICommandHandler<KickGuildUserCommand, bool>
{
    public async Task<GuildDto?> HandleAsync(AcceptGuildInvitationCommand command, CancellationToken cancellationToken = default)
    {
        var guild = await guildService.AcceptInvitationAsync(userContext.UserId, command.InvitationCode, cancellationToken);
        return guild is null ? null : GuildMapper.ToDto(guild);
    }

    public async Task<bool> HandleAsync(LeaveGuildCommand command, CancellationToken cancellationToken = default)
    {
        var userId = userContext.UserId;
        var guild = await guildRepository.GetByIdAsync(command.GuildId, cancellationToken);
        if (guild is null || guild.OwnerId == userId)
            return false;

        var result = await guildRepository.RemoveMembershipAsync(
            command.GuildId, userId,
            new GuildEventLog
            {
                Id = idGenerator.CreateId(),
                GuildId = command.GuildId,
                EventType = GuildEventType.UserLeft,
                EntityId = userId,
                CreatedAt = DateTime.UtcNow,
                CreatedById = userId,
            }, cancellationToken);

        if (result)
        {
            onlineCache.RemoveUserFromGuild(command.GuildId, userId);
            await realTimeNotifier.LeaveGuildAsync(userId, command.GuildId, cancellationToken);
        }
        return result;
    }

    public async Task<bool> HandleAsync(KickGuildUserCommand command, CancellationToken cancellationToken = default)
    {
        var actorId = userContext.UserId;
        var guild = await guildRepository.GetByIdAsync(command.GuildId, cancellationToken);
        if (guild is null || guild.OwnerId == command.UserId || actorId == command.UserId
            || !guild.GuildUsers.Any(x => x.UserId == actorId))
            return false;

        var result = await guildRepository.RemoveMembershipAsync(
            command.GuildId, command.UserId,
            new GuildEventLog
            {
                Id = idGenerator.CreateId(),
                GuildId = command.GuildId,
                EventType = GuildEventType.UserKicked,
                EntityId = command.UserId,
                CreatedAt = DateTime.UtcNow,
                CreatedById = actorId,
            }, cancellationToken);

        if (result)
        {
            onlineCache.RemoveUserFromGuild(command.GuildId, command.UserId);
            await realTimeNotifier.LeaveGuildAsync(command.UserId, command.GuildId, cancellationToken);
        }
        return result;
    }
}
