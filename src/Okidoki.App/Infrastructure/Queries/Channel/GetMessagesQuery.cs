namespace Okidoki.App.Infrastructure.Queries.Channel;


[RequiresPermission(GuildPermissions.ReadContent)]
public sealed record GetMessagesQuery(
    long ChannelId,
    long? Cursor,
    QueryDirection Direction)
        : IQuery<IReadOnlyList<ChatMessageDto>>, IGuildChannelOperation;