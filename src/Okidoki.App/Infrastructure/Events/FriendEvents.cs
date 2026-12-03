namespace Okidoki.App.Infrastructure.Events;

public sealed record FriendRequestCreatedEvent(FriendRequest Request) : IEvent;
public sealed record FriendRequestRevokedEvent(long SenderId, long TargetId) : IEvent;
public sealed record FriendshipCreatedEvent(FriendRelation Relation) : IEvent;
