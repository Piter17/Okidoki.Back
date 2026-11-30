using Okidoki.App.Infrastructure.Events;
using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.App.Handlers.Events.Friend;

public sealed class FriendEventHandler(IRealTimeNotifier notifier, IOnlineCache cache)
    : IEventHandler<FriendRequestCreatedEvent>,
      IEventHandler<FriendRequestRevokedEvent>,
      IEventHandler<FriendshipCreatedEvent>
{
    public Task HandleAsync(FriendRequestCreatedEvent message, CancellationToken cancellationToken = default)
        => notifier.FriendRequestSentAsync(message.Request.TargetId, message.Request.Sender, cancellationToken);

    public Task HandleAsync(FriendRequestRevokedEvent message, CancellationToken cancellationToken = default)
        => notifier.FriendRequestRevokedAsync(message.TargetId, message.SenderId, cancellationToken);

    public Task HandleAsync(FriendshipCreatedEvent message, CancellationToken cancellationToken = default)
    {
        var relation = message.Relation;
        cache.AddFriends(relation.UserAId, relation.UserBId);
        return Task.WhenAll(
            notifier.FriendAddedAsync(relation.UserAId, relation.UserB, relation.CreatedAt, cancellationToken),
            notifier.FriendAddedAsync(relation.UserBId, relation.UserA, relation.CreatedAt, cancellationToken));
    }
}
