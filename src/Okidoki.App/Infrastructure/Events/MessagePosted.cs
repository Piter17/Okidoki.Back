public sealed record MessagePostedEvent(ChatMessage Message) : IEvent;

public sealed record MessageEditedEvent(ChatMessage Message) : IEvent;

public sealed record MessageDeletedEvent(long ChannelId, long MessageId) : IEvent;
