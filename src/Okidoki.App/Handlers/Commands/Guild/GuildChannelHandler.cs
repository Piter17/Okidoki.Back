using IdGen;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class GuildChannelHandler(
    IGuildRepository guildRepository,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IIdGenerator<long> idGenerator,
    IUserContext userContext)
    : ICommandHandler<CreateGuildChannelCommand, GuildChannelDto>,
      ICommandHandler<RemoveGuildChannelCommand, bool>
{
    public async Task<GuildChannelDto> HandleAsync(CreateGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var guild = await guildRepository.GetByIdAsync(command.GuildId, cancellationToken)
            ?? throw new InvalidOperationException($"Guild {command.GuildId} not found.");
        var channel = new GuildChannel
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            ChannelGroupId = command.GroupId,
            Name = command.Name,
            Type = command.Type,
            OrderNumber = guild.Channels?.Count > 0 ? guild.Channels.Max(x => x.OrderNumber) + 1 : 0,
        };
        await guildRepository.AddChannelAsync(channel, new GuildEventLog
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            EventType = GuildEventType.ChannelAdded,
            EntityId = channel.Id,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userContext.UserId,
        }, cancellationToken);
        onlineCache.AddChannel(command.GuildId, channel.Id);
        await realTimeNotifier.AddChannelAsync(command.GuildId, channel, cancellationToken);
        return GuildMapper.ToDto(channel);
    }

    public async Task<bool> HandleAsync(RemoveGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var guild = await guildRepository.GetByIdAsync(command.GuildId, cancellationToken);
        if (guild is null || !guild.GuildUsers.Any(x => x.UserId == userContext.UserId))
            return false;

        var removed = await guildRepository.RemoveChannelAsync(command.GuildId, command.ChannelId, new GuildEventLog
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            EventType = GuildEventType.ChannelRemoved,
            EntityId = command.ChannelId,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userContext.UserId,
        }, cancellationToken);
        if (removed)
        {
            onlineCache.RemoveChannel(command.GuildId, command.ChannelId);
            await realTimeNotifier.RemoveChannelAsync(command.GuildId, command.ChannelId, cancellationToken);
        }
        return removed;
    }
}
