using Okidoki.App.Infrastructure.Queries.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Queries.Channel;

public class GetMessagesHandler(
    IChatRepository chatRepository,
    IUserContext userContext)
    : IQueryHandler<GetMessagesQuery, IReadOnlyList<ChatMessageDto>>
{
    public async Task<IReadOnlyList<ChatMessageDto>> HandleAsync(
        GetMessagesQuery message,
        CancellationToken cancellationToken = default)
    {
        var uid = userContext.UserId;
        Console.WriteLine(uid);
        var messages = await chatRepository.GetMessagesAsync(
            message.ChannelId,
            message.Direction,
            message.Cursor,
            cancellationToken
        );

        return [.. messages.Select(ChatMessageMapper.ToDto)];
    }
}

