using Okidoki.App.Services;

namespace Okidoki.App.Interfaces.Services;

public interface IFriendRequestService
{
    Task<FriendRequestSendResult> SendAsync(FriendPair pair, long senderId, User target, CancellationToken cancellationToken = default);
    Task<bool> AcceptAsync(long senderId, long targetId, CancellationToken cancellationToken = default);
    Task<bool> DeclineAsync(long senderId, long targetId, CancellationToken cancellationToken = default);
    Task<bool> RevokeAsync(long senderId, long targetId, CancellationToken cancellationToken = default);
}
