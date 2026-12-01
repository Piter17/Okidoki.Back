using IdGen;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Channel;

public class PostMessageHandler(
    IChatRepository chatRepository,
    IIdGenerator<long> idGenerator,
    IUserContext userContext,
    IExecutionContext executionContext,
    IEventMediator eventMediator
)
    : ICommandHandler<PostMessageCommand, ChatMessageDto>,
        ICommandCompletionHandler<PostMessageCommand, ChatMessageDto>
{
    public async Task<ChatMessageDto> HandleAsync(
        PostMessageCommand message,
        CancellationToken cancellationToken = default
    )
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
        executionContext.Data.Set(msg);

        return ChatMessageMapper.ToDto(msg);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<PostMessageCommand, ChatMessageDto> context,
        CancellationToken cancellationToken
    )
    {
        if (context.Outcome != MediationOutcome.Succeeded)
            return Task.CompletedTask;
        var msg = executionContext.Data.Get<ChatMessage>();
        return eventMediator.PublishAsync(new MessagePostedEvent(msg), cancellationToken);
    }
}

public class EditMessageHandler(
    IChatRepository chatRepository,
    IExecutionContext executionContext,
    IEventMediator eventMediator
)
    : ICommandHandler<EditMessageCommand, ChatMessageDto>,
        ICommandCompletionHandler<EditMessageCommand, ChatMessageDto>
{
    public async Task<ChatMessageDto> HandleAsync(
        EditMessageCommand message,
        CancellationToken cancellationToken = default
    )
    {
        var msg = executionContext.Data.Get<ChatMessage>();

        msg.Content = message.Content;
        msg.ModifiedTime = DateTime.UtcNow;

        await chatRepository.UpdateAsync(msg, cancellationToken);
        executionContext.Data.Set(msg);

        return ChatMessageMapper.ToDto(msg);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<EditMessageCommand, ChatMessageDto> context,
        CancellationToken cancellationToken
    )
    {
        if (context.Outcome != MediationOutcome.Succeeded)
            return Task.CompletedTask;
        var msg = executionContext.Data.Get<ChatMessage>();
        return eventMediator.PublishAsync(new MessageEditedEvent(msg), cancellationToken);
    }
}

public class DeleteMessageHandler(
    IChatRepository chatRepository,
    IExecutionContext executionContext,
    IEventMediator eventMediator
) : ICommandHandler<DeleteMessageCommand>, ICommandCompletionHandler<DeleteMessageCommand>
{
    public async Task HandleAsync(
        DeleteMessageCommand message,
        CancellationToken cancellationToken = default
    )
    {
        var msg = executionContext.Data.Get<ChatMessage>();
        await chatRepository.DeleteAsync(msg, cancellationToken);
    }

    public Task HandleCompletionAsync(
        MessageCompletionContext<DeleteMessageCommand> context,
        CancellationToken cancellationToken
    )
    {
        if (context.Outcome != MediationOutcome.Succeeded)
            return Task.CompletedTask;
        return eventMediator.PublishAsync(
            new MessageDeletedEvent(context.Message.ChannelId, context.Message.MessageId),
            cancellationToken
        );
    }
}

