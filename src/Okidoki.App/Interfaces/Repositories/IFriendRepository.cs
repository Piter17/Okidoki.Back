using Okidoki.Domain.Entities;

namespace Okidoki.App.Interfaces.Repositories;

public enum FriendRequestSendStatus
{
    Created,
    AlreadyPending,
    Reopened,
    Accepted,
    AlreadyFriends,
}

public sealed record FriendRequestSendResult(FriendRequestSendStatus Status, FriendRequest? Request);

public interface IFriendRepository
{
    Task<List<FriendRelation>> GetFriendsAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<FriendRequest>> GetReceivedRequestsAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<FriendRequest>> GetSentRequestsAsync(long userId, CancellationToken cancellationToken = default);
    Task<FriendRequestSendResult> SendRequestAsync(User sender, User target, CancellationToken cancellationToken = default);
    Task<bool> UpdateRequestStateAsync(long senderId, long targetId, InvitationState state, CancellationToken cancellationToken = default);
}
