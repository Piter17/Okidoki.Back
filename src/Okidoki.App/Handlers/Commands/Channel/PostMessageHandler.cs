using IdGen;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Channel;

public class PostMessageHandler(
    IChatRepository chatRepository,
    IRealTimeNotifier realTimeNotifier,
    IIdGenerator<long> idGenerator,
    IUserContext userContext,
    IExecutionContext executionContext
)
    : ICommandHandler<PostMessageCommand, ChatMessageDto>,
      ICommandHandler<EditMessageCommand, ChatMessageDto>,
      ICommandHandler<DeleteMessageCommand>
{
    public async Task<ChatMessageDto> HandleAsync(PostMessageCommand message, CancellationToken cancellationToken = default)
    {
        var msg = new ChatMessage
        {
            Id = idGenerator.CreateId(),
            ChannelId = message.ChannelId,
            SenderId = userContext.UserId,
            Content = message.Content,
            SendTime = DateTime.UtcNow,
        };

        await chatRepository.AddAsync(msg, cancellationToken);

        await realTimeNotifier.AddMessageAsync(
            message.ChannelId, msg, cancellationToken);

        return ChatMessageMapper.ToDto(msg);
    }

    public async Task<ChatMessageDto> HandleAsync(EditMessageCommand message, CancellationToken cancellationToken = default)
    {
        var msg = executionContext.Data.Get<ResolvedChatMessage>().Message
            ?? throw new InvalidOperationException($"Message {message.MessageId} not found.");

        msg.Content = message.Content;
        msg.ModifiedTime = DateTime.UtcNow;
        await chatRepository.UpdateAsync(msg, cancellationToken);
        var guildId = await chatRepository.GetGuildIdForChannelAsync(message.ChannelId, cancellationToken);
        if (guildId.HasValue)
        {
            await realTimeNotifier.EditMessageAsync(message.ChannelId, msg, cancellationToken);
        }

        return ChatMessageMapper.ToDto(msg);
    }

    public async Task HandleAsync(DeleteMessageCommand message, CancellationToken cancellationToken = default)
    {
        var msg = executionContext.Data.Get<ResolvedChatMessage>().Message;

        if (msg is null)
        {
            return;
        }

        var guildId = await chatRepository.GetGuildIdForChannelAsync(message.ChannelId, cancellationToken);
        await chatRepository.DeleteAsync(msg, cancellationToken);

        if (guildId.HasValue)
        {
            await realTimeNotifier.DeleteMessageAsync(message.ChannelId, msg.Id, cancellationToken);
        }
    }
}
