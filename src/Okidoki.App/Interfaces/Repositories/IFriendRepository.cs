using Okidoki.Domain.Entities;

namespace Okidoki.App.Interfaces.Repositories;

public interface IFriendRepository
{
    Task<List<FriendRelation>> GetFriendsAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<FriendRequest>> GetReceivedRequestsAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<FriendRequest>> GetSentRequestsAsync(long userId, CancellationToken cancellationToken = default);
    Task<bool> AreFriendsAsync(FriendPair pair, CancellationToken cancellationToken = default);
    /// <summary>Loads tracked pair state. Mutations must run inside an IFriendPairTransaction.</summary>
    Task<FriendPairState> LoadPairAsync(FriendPair pair, CancellationToken cancellationToken = default);
    Task AddRequestAsync(FriendRequest request, CancellationToken cancellationToken = default);
    Task AddRelationAsync(FriendRelation relation, CancellationToken cancellationToken = default);
}
