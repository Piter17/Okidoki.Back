using LiteBus.Commands.Abstractions;
using Okidoki.Domain.Entities;

namespace Okidoki.App.Infrastructure.Commands.Channel;

[RequiresPermission(GuildPermissions.SendMessages)]
public sealed record PostMessageCommand(
    long ChannelId,
    string Content)
        : IChannelCommand<ChatMessageDto>;

[RequiresPermission(GuildPermissions.SendMessages)]
public sealed record EditMessageCommand(
    long ChannelId,
    long MessageId,
    string Content)
        : IChannelCommand<ChatMessageDto>, IGuildMessageOperation;

[RequiresPermission(GuildPermissions.SendMessages)]
public sealed record DeleteMessageCommand(
    long ChannelId,
    long MessageId)
        : IChannelCommand, IGuildMessageOperation;