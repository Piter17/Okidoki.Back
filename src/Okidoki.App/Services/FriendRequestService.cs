using Okidoki.App.Infrastructure.Events;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Services;

public enum FriendRequestSendStatus
{
    Created,
    AlreadyPending,
    Reopened,
    Accepted,
    AlreadyFriends,
}

public sealed record FriendRequestSendResult(
    FriendRequestSendStatus Status,
    FriendRequest? Request,
    FriendRelation? Friendship = null);

public sealed class FriendRequestService(
    IFriendRepository repository,
    IUserRepository users,
    IFriendPairTransaction transactions,
    IEventMediator events) : IFriendRequestService
{
    public async Task<FriendRequestSendResult> SendAsync(FriendPair pair, long senderId, User target, CancellationToken cancellationToken = default)
    {
        if (pair.OtherUserId(senderId) != target.Id)
            throw new ArgumentException("The target does not match the friend pair.", nameof(target));

        var result = await transactions.ExecuteAsync(pair, async ct =>
        {
            var state = await repository.LoadPairAsync(pair, ct);
            if (state.Relation is not null)
                return new FriendRequestSendResult(FriendRequestSendStatus.AlreadyFriends, null);

            var outgoing = state.GetRequest(senderId);
            var incoming = state.GetRequest(target.Id);
            if (outgoing?.State == InvitationState.Accepted)
                throw new InvalidOperationException("Accepted friend request has no corresponding friendship.");

            var reciprocal = incoming?.State == InvitationState.Sent;
            var status = reciprocal ? FriendRequestSendStatus.Accepted
                : outgoing is null ? FriendRequestSendStatus.Created
                : outgoing.State == InvitationState.Sent ? FriendRequestSendStatus.AlreadyPending
                : FriendRequestSendStatus.Reopened;

            if (outgoing is null)
            {
                var sender = await users.GetUserAsync(senderId, ct)
                    ?? throw new InvalidOperationException($"User {senderId} not found.");
                outgoing = new FriendRequest { SenderId = senderId, Sender = sender, TargetId = target.Id, Target = target };
                await repository.AddRequestAsync(outgoing, ct);
            }

            FriendRelation? relation = null;
            if (status != FriendRequestSendStatus.AlreadyPending)
            {
                var now = DateTime.UtcNow;
                outgoing.State = reciprocal ? InvitationState.Accepted : InvitationState.Sent;
                outgoing.CreatedAt = now;
                if (reciprocal)
                {
                    incoming!.State = InvitationState.Accepted;
                    relation = CreateRelation(pair, outgoing, now);
                    await repository.AddRelationAsync(relation, ct);
                }
            }
            return new FriendRequestSendResult(status, outgoing, relation);
        }, cancellationToken);

        if (result.Status == FriendRequestSendStatus.Created)
            await events.PublishAsync(new FriendRequestCreatedEvent(
                result.Request ?? throw new InvalidOperationException("Created friend request has no request.")), cancellationToken);
        if (result.Status == FriendRequestSendStatus.Accepted)
            await events.PublishAsync(new FriendshipCreatedEvent(
                result.Friendship ?? throw new InvalidOperationException("Accepted friend request has no friendship.")), cancellationToken);
        return result;
    }

    public async Task<bool> AcceptAsync(long senderId, long targetId, CancellationToken cancellationToken = default)
    {
        if (senderId == targetId)
            return false;

        var pair = new FriendPair(senderId, targetId);
        var relation = await transactions.ExecuteAsync<FriendRelation?>(pair, async ct =>
        {
            var state = await repository.LoadPairAsync(pair, ct);
            var request = state.GetRequest(senderId);
            if (request?.State != InvitationState.Sent)
                return null;
            if (state.Relation is not null)
                throw new InvalidOperationException("Pending friend request already has a corresponding friendship.");

            request.State = InvitationState.Accepted;
            var friendship = CreateRelation(pair, request, DateTime.UtcNow);
            await repository.AddRelationAsync(friendship, ct);
            return friendship;
        }, cancellationToken);

        if (relation is null)
            return false;
        await events.PublishAsync(new FriendshipCreatedEvent(relation), cancellationToken);
        return true;
    }

    public async Task<bool> DeclineAsync(long senderId, long targetId, CancellationToken cancellationToken = default)
        => await ChangePendingAsync(senderId, targetId, InvitationState.Declined, cancellationToken) is not null;

    public async Task<bool> RevokeAsync(long senderId, long targetId, CancellationToken cancellationToken = default)
    {
        var request = await ChangePendingAsync(senderId, targetId, InvitationState.Revoked, cancellationToken);
        if (request is null)
            return false;
        await events.PublishAsync(new FriendRequestRevokedEvent(senderId, targetId), cancellationToken);
        return true;
    }

    private Task<FriendRequest?> ChangePendingAsync(long senderId, long targetId, InvitationState state, CancellationToken cancellationToken)
    {
        if (senderId == targetId)
            return Task.FromResult<FriendRequest?>(null);

        var pair = new FriendPair(senderId, targetId);
        return transactions.ExecuteAsync<FriendRequest?>(pair, async ct =>
        {
            var pairState = await repository.LoadPairAsync(pair, ct);
            var request = pairState.GetRequest(senderId);
            if (request?.State != InvitationState.Sent)
                return null;
            request.State = state;
            return request;
        }, cancellationToken);
    }

    private static FriendRelation CreateRelation(FriendPair pair, FriendRequest request, DateTime createdAt)
        => new()
        {
            UserAId = pair.UserAId,
            UserA = request.SenderId == pair.UserAId ? request.Sender : request.Target,
            UserBId = pair.UserBId,
            UserB = request.SenderId == pair.UserBId ? request.Sender : request.Target,
            CreatedAt = createdAt,
        };
}
