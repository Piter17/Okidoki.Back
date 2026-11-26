using Okidoki.App.Infrastructure.Queries.Friend;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Queries.Friend;

public sealed class FriendQueryHandler(IFriendRepository repository, IUserContext userContext)
    : IQueryHandler<GetFriendsQuery, List<FriendDto>>,
      IQueryHandler<GetReceivedFriendRequestsQuery, List<ReceivedRequestDto>>,
      IQueryHandler<GetSentFriendRequestsQuery, List<SentRequestDto>>
{
    public async Task<List<FriendDto>> HandleAsync(GetFriendsQuery query, CancellationToken cancellationToken = default)
    {
        var userId = userContext.UserId;
        var relations = await repository.GetFriendsAsync(userId, cancellationToken);
        return relations.ConvertAll(relation => FriendMapper.ToDto(
            relation.UserAId == userId ? relation.UserB : relation.UserA, relation.CreatedAt));
    }

    public async Task<List<ReceivedRequestDto>> HandleAsync(GetReceivedFriendRequestsQuery query, CancellationToken cancellationToken = default)
        => (await repository.GetReceivedRequestsAsync(userContext.UserId, cancellationToken)).ConvertAll(FriendMapper.ToReceivedDto);

    public async Task<List<SentRequestDto>> HandleAsync(GetSentFriendRequestsQuery query, CancellationToken cancellationToken = default)
        => (await repository.GetSentRequestsAsync(userContext.UserId, cancellationToken)).ConvertAll(FriendMapper.ToSentDto);
}
