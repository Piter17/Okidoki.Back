namespace Okidoki.App.Infrastructure.Queries.Friend;

public sealed record GetFriendsQuery : IQuery<List<FriendDto>>;
public sealed record GetReceivedFriendRequestsQuery : IQuery<List<ReceivedRequestDto>>;
public sealed record GetSentFriendRequestsQuery : IQuery<List<SentRequestDto>>;
