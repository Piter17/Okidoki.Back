using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Mapping;
using Okidoki.App.Services;

namespace Okidoki.App.Handlers.Commands.Friend;

public sealed class FriendCommandHandler(
    IFriendRequestService requests,
    IExecutionContext executionContext,
    IUserContext userContext)
    : ICommandHandler<SendFriendRequestByIdCommand, SendFriendRequestResult>,
      ICommandHandler<SendFriendRequestByUsernameCommand, SendFriendRequestResult>,
      ICommandHandler<AcceptFriendRequestCommand, bool>,
      ICommandHandler<DeclineFriendRequestCommand, bool>,
      ICommandHandler<RevokeFriendRequestCommand, bool>
{
    public async Task<SendFriendRequestResult> HandleAsync(SendFriendRequestByIdCommand command, CancellationToken cancellationToken = default)
        => await SendAsync(cancellationToken);

    public async Task<SendFriendRequestResult> HandleAsync(SendFriendRequestByUsernameCommand command, CancellationToken cancellationToken = default)
        => await SendAsync(cancellationToken);

    private async Task<SendFriendRequestResult> SendAsync(CancellationToken cancellationToken)
    {
        var context = executionContext.Data.Get<SendFriendRequestContext>();
        var result = await requests.SendAsync(context.Pair, userContext.UserId, context.Target, cancellationToken);
        if (result.Status == FriendRequestSendStatus.AlreadyFriends)
            return new(SendFriendRequestOutcome.AlreadyFriends);
        return new(SendFriendRequestOutcome.Success,
            FriendMapper.ToSentDto(result.Request ?? throw new InvalidOperationException("Friend request was not returned.")));
    }

    public Task<bool> HandleAsync(AcceptFriendRequestCommand command, CancellationToken cancellationToken = default)
        => requests.AcceptAsync(command.SenderId, userContext.UserId, cancellationToken);

    public Task<bool> HandleAsync(DeclineFriendRequestCommand command, CancellationToken cancellationToken = default)
        => requests.DeclineAsync(command.SenderId, userContext.UserId, cancellationToken);

    public Task<bool> HandleAsync(RevokeFriendRequestCommand command, CancellationToken cancellationToken = default)
        => requests.RevokeAsync(userContext.UserId, command.TargetId, cancellationToken);
}
