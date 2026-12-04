namespace Okidoki.Domain.Entities;

public readonly record struct FriendPair
{
    public long UserAId { get; }
    public long UserBId { get; }

    public FriendPair(long firstId, long secondId)
    {
        if (firstId == secondId)
            throw new ArgumentException("A friendship requires two different users.");

        UserAId = Math.Min(firstId, secondId);
        UserBId = Math.Max(firstId, secondId);
    }

    public long OtherUserId(long userId)
        => userId == UserAId ? UserBId
            : userId == UserBId ? UserAId
            : throw new ArgumentException("The user does not belong to this pair.", nameof(userId));
}

public sealed record FriendPairState(
    FriendPair Pair,
    FriendRelation? Relation,
    IReadOnlyList<FriendRequest> Requests)
{
    public FriendRequest? GetRequest(long senderId)
    {
        var targetId = Pair.OtherUserId(senderId);
        return Requests.SingleOrDefault(x => x.SenderId == senderId && x.TargetId == targetId);
    }
}
