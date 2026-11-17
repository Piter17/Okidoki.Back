using LiteBus.Commands.Abstractions;
using Okidoki.Domain.Entities;

namespace Okidoki.App.Infrastructure.Commands.Channel;

public sealed record PostMessageCommand(
    long ChannelId,
    string Content)
        : IChannelCommand<ChatMessageDto>;

public sealed record EditMessageCommand(
    long ChannelId,
    long MessageId,
    string Content)
        : IChannelCommand<ChatMessageDto>;

public sealed record DeleteMessageCommand(
    long ChannelId,
    long MessageId)
        : IChannelCommand;