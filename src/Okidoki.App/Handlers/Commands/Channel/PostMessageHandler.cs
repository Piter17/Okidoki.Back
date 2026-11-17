using IdGen;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Channel;

public class PostMessageHandler(
    IChatRepository chatRepository,
    IRealTimeNotifier realTimeNotifier,
    IIdGenerator<long> idGenerator,
    IUserContext userContext
)
    : ICommandHandler<PostMessageCommand, ChatMessageDto>,
      ICommandHandler<EditMessageCommand, ChatMessageDto>,
      ICommandHandler<DeleteMessageCommand>
{
    public async Task<ChatMessageDto> HandleAsync(PostMessageCommand message, CancellationToken cancellationToken = default)
    {
        // var guildId = await chatRepository.GetGuildIdForChannelAsync(guildChannelId, cancellationToken)
        //     ?? throw new InvalidOperationException($"Channel {guildChannelId} not found.");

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
        var msg = await chatRepository.GetMessageAsync(message.MessageId, cancellationToken)
            ?? throw new InvalidOperationException($"Message {message.MessageId} not found.");

        if (msg.SenderId != userContext.UserId)
        {
            throw new UnauthorizedAccessException("Only the message author can edit it.");
        }

        msg.Content = message.Content;
        msg.ModifiedTime = DateTime.UtcNow;
        await chatRepository.UpdateAsync(msg, cancellationToken);
        var guildId = await chatRepository.GetGuildIdForChannelAsync(message.ChannelId, cancellationToken);
        if (guildId.HasValue)
        {
            await realTimeNotifier.EditMessageAsync(guildId.Value, msg, cancellationToken);
        }

        return ChatMessageMapper.ToDto(msg);
    }

    public async Task HandleAsync(DeleteMessageCommand message, CancellationToken cancellationToken = default)
    {
        var msg = await chatRepository.GetMessageAsync(message.MessageId, cancellationToken);

        if (message is null || msg?.SenderId != userContext.UserId)
        {
            return;
        }

        var guildId = await chatRepository.GetGuildIdForChannelAsync(message.ChannelId, cancellationToken);
        await chatRepository.DeleteAsync(msg, cancellationToken);

        if (guildId.HasValue)
        {
            await realTimeNotifier.DeleteMessageAsync(guildId.Value, msg.Id, cancellationToken);
        }
    }
}
