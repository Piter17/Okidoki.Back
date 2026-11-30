using IdGen;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

[HandlerPriority(HandlerPriorities.UnitOfWork + 1)]
public sealed class GuildChannelHandler(
    IGuildRepository guildRepository,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IIdGenerator<long> idGenerator,
    IExecutionContext execution)
    : ICommandHandler<CreateGuildChannelCommand, GuildChannelDto>,
      ICommandHandler<RemoveGuildChannelCommand, bool>,
      ICommandCompletionHandler<CreateGuildChannelCommand, GuildChannelDto>,
      ICommandCompletionHandler<RemoveGuildChannelCommand, bool>
{
    public async Task<GuildChannelDto> HandleAsync(CreateGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var guild = execution.Data.Get<Okidoki.Domain.Entities.Guild>();
        var channel = new GuildChannel
        {
            Id = idGenerator.CreateId(),
            GuildId = command.GuildId,
            ChannelGroupId = command.GroupId,
            Name = command.Name,
            Type = command.Type,
            OrderNumber = guild.Channels?.Count > 0 ? guild.Channels.Max(x => x.OrderNumber) + 1 : 0,
        };
        await guildRepository.AddChannelAsync(channel, cancellationToken);
        execution.Data.Set(channel);
        return GuildMapper.ToDto(channel);
    }

    public Task<bool> HandleAsync(RemoveGuildChannelCommand command, CancellationToken cancellationToken = default)
    {
        var channel = execution.Data.Get<GuildChannel>();
        guildRepository.RemoveChannel(channel);
        return Task.FromResult(true);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<CreateGuildChannelCommand, GuildChannelDto> context,
        CancellationToken cancellationToken)
    {
        if (context.Outcome != MediationOutcome.Succeeded)
            return Task.CompletedTask;

        var channel = execution.Data.Get<GuildChannel>();
        onlineCache.AddChannel(channel.GuildId, channel.Id);
        return realTimeNotifier.AddChannelAsync(channel.GuildId, channel, cancellationToken);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<RemoveGuildChannelCommand, bool> context,
        CancellationToken cancellationToken)
    {
        if (context.Outcome != MediationOutcome.Succeeded || context.MessageResult is false)
            return Task.CompletedTask;

        var channel = execution.Data.Get<GuildChannel>();
        onlineCache.RemoveChannel(channel.GuildId, channel.Id);
        return realTimeNotifier.RemoveChannelAsync(channel.GuildId, channel.Id, cancellationToken);
    }
}
