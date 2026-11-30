using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Infrastructure.Queries.Friend;

namespace Okidoki.Api.Controllers;

public class FriendsController(ICommandMediator commands, IQueryMediator queries) : BaseController
{
    [HttpGet]
    public async Task<Ok<List<FriendDto>>> GetFriends(CancellationToken cancellationToken)
        => TypedResults.Ok(await queries.QueryAsync(new GetFriendsQuery(), cancellationToken));

    /// <summary>Returns pending requests received by the current user.</summary>
    [HttpGet("receivedRequests")]
    public async Task<Ok<List<ReceivedRequestDto>>> GetReceivedRequestsAsync(CancellationToken cancellationToken)
        => TypedResults.Ok(await queries.QueryAsync(new GetReceivedFriendRequestsQuery(), cancellationToken));

    /// <summary>Returns pending requests sent by the current user.</summary>
    [HttpGet("sentRequests")]
    public async Task<Ok<List<SentRequestDto>>> GetSentRequestsAsync(CancellationToken cancellationToken)
        => TypedResults.Ok(await queries.QueryAsync(new GetSentFriendRequestsQuery(), cancellationToken));

    /// <summary>Sends or renews a request; a reciprocal pending request creates a friendship.</summary>
    /// <remarks>Only the first request in a direction sends a notification. Existing friendships return 409.</remarks>
    [HttpPost("sendInviteById")]
    public async Task<Results<Ok<SentRequestDto>, BadRequest, NotFound, Conflict>> SendRequestById(
        [FromQuery] SnowflakeId userId,
        CancellationToken cancellationToken)
        => ToResult(await commands.SendAsync(new SendFriendRequestByIdCommand(userId), cancellationToken));

    /// <summary>Sends a friend request by username using the same rules as sending by ID.</summary>
    [HttpPost("sendInvite")]
    public async Task<Results<Ok<SentRequestDto>, BadRequest, NotFound, Conflict>> SendRequestByUsername(
        [FromQuery] string username,
        CancellationToken cancellationToken)
        => ToResult(await commands.SendAsync(new SendFriendRequestByUsernameCommand(username), cancellationToken));

    /// <summary>Revokes a pending request and notifies its recipient.</summary>
    [HttpPut("revokeRequest")]
    public async Task<Results<NoContent, NotFound>> RevokeRequest(
        [FromQuery] SnowflakeId targetId,
        CancellationToken cancellationToken)
        => await commands.SendAsync(new RevokeFriendRequestCommand(targetId), cancellationToken)
            ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Accepts a pending request and notifies both users about the new friendship.</summary>
    [HttpPut("acceptRequest")]
    public async Task<Results<NoContent, NotFound>> AcceptRequest(
        [FromQuery] SnowflakeId senderId,
        CancellationToken cancellationToken)
        => await commands.SendAsync(new AcceptFriendRequestCommand(senderId), cancellationToken)
            ? TypedResults.NoContent() : TypedResults.NotFound();

    [HttpPut("declineRequest")]
    public async Task<Results<NoContent, NotFound>> DeclineRequest(
        [FromQuery] SnowflakeId senderId,
        CancellationToken cancellationToken)
        => await commands.SendAsync(new DeclineFriendRequestCommand(senderId), cancellationToken)
            ? TypedResults.NoContent() : TypedResults.NotFound();

    private static Results<Ok<SentRequestDto>, BadRequest, NotFound, Conflict> ToResult(
        SendFriendRequestResult result)
        => result.Outcome switch
        {
            SendFriendRequestOutcome.Success => TypedResults.Ok(
                result.Request ?? throw new InvalidOperationException("Successful friend request has no result.")),
            SendFriendRequestOutcome.TargetNotFound => TypedResults.NotFound(),
            SendFriendRequestOutcome.Self => TypedResults.BadRequest(),
            SendFriendRequestOutcome.AlreadyFriends => TypedResults.Conflict(),
            _ => throw new InvalidOperationException($"Unknown friend request outcome: {result.Outcome}."),
        };
}
