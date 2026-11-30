using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.App.Handlers.Events.Channel;

public class MessagePostedEventHandler(IRealTimeNotifier realTimeNotifier)
    : IEventHandler<MessagePostedEvent>,
        IEventHandler<MessageEditedEvent>,
        IEventHandler<MessageDeletedEvent>
{
    public Task HandleAsync(
        MessagePostedEvent message,
        CancellationToken cancellationToken = default
    )
    {
        return realTimeNotifier.AddMessageAsync(
            message.Message.ChannelId,
            message.Message,
            cancellationToken
        );
    }

    public Task HandleAsync(
        MessageEditedEvent message,
        CancellationToken cancellationToken = default
    )
    {
        return realTimeNotifier.EditMessageAsync(
            message.Message.ChannelId,
            message.Message,
            cancellationToken
        );
    }

    public Task HandleAsync(
        MessageDeletedEvent message,
        CancellationToken cancellationToken = default
    )
    {
        return realTimeNotifier.DeleteMessageAsync(
            message.ChannelId,
            message.MessageId,
            cancellationToken
        );
    }
}

