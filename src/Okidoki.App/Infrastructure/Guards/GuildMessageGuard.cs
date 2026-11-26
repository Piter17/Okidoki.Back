using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Infrastructure.Guards;

internal sealed record ResolvedChatMessage(ChatMessage? Message);

[HandlerPriority(10)]
public sealed class GuildMessageGuard(
    IChatRepository chatRepository,
    IUserContext userContext,
    IExecutionContext executionContext)
    : ICommandGuard<EditMessageCommand>, ICommandGuard<DeleteMessageCommand>
{
    public async Task<Verdict> DecideAsync(EditMessageCommand command, CancellationToken cancellationToken = default)
    {
        var message = await chatRepository.GetMessageAsync(command.MessageId, cancellationToken)
            ?? throw new InvalidOperationException($"Message {command.MessageId} not found.");

        if (message.ChannelId != command.ChannelId || message.SenderId != userContext.UserId)
            return Verdict.Deny("Only the message author can edit it in its channel.");

        executionContext.Data.Set(new ResolvedChatMessage(message));
        return Verdict.Allow;
    }

    public async Task<Verdict> DecideAsync(DeleteMessageCommand command, CancellationToken cancellationToken = default)
    {
        var message = await chatRepository.GetMessageAsync(command.MessageId, cancellationToken);
        if (message is not null && (message.ChannelId != command.ChannelId || message.SenderId != userContext.UserId))
            return Verdict.Deny("Only the message author can delete it from its channel.");

        executionContext.Data.Set(new ResolvedChatMessage(message));
        return Verdict.Allow;
    }
}
