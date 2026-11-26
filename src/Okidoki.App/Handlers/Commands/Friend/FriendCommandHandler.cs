using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Friend;

public sealed class FriendCommandHandler(
    IFriendRepository repository,
    IUserRepository users,
    IRealTimeNotifier notifier,
    IOnlineCache cache,
    IUserContext userContext)
    : ICommandHandler<SendFriendRequestByIdCommand, SendFriendRequestResult>,
      ICommandHandler<SendFriendRequestByUsernameCommand, SendFriendRequestResult>,
      ICommandHandler<AcceptFriendRequestCommand, bool>,
      ICommandHandler<DeclineFriendRequestCommand, bool>,
      ICommandHandler<RevokeFriendRequestCommand, bool>
{
    public async Task<SendFriendRequestResult> HandleAsync(SendFriendRequestByIdCommand command, CancellationToken cancellationToken = default)
        => await SendAsync(await users.GetUserAsync(command.TargetId, cancellationToken), cancellationToken);

    public async Task<SendFriendRequestResult> HandleAsync(SendFriendRequestByUsernameCommand command, CancellationToken cancellationToken = default)
        => await SendAsync(await users.GetByUsernameAsync(command.Username, cancellationToken), cancellationToken);

    private async Task<SendFriendRequestResult> SendAsync(User? target, CancellationToken cancellationToken)
    {
        if (target is null)
            return new(SendFriendRequestOutcome.TargetNotFound);
        if (target.Id == userContext.UserId)
            return new(SendFriendRequestOutcome.Self);

        var sender = await users.GetUserAsync(userContext.UserId, cancellationToken)
            ?? throw new InvalidOperationException($"User {userContext.UserId} not found.");
        var result = await repository.SendRequestAsync(sender, target, cancellationToken);
        if (result.Status == FriendRequestSendStatus.AlreadyFriends)
            return new(SendFriendRequestOutcome.AlreadyFriends);
        if (result.Status == FriendRequestSendStatus.Accepted)
            cache.AddFriends(sender.Id, target.Id);
        if (result.Status == FriendRequestSendStatus.Created)
            await notifier.FriendRequestSentAsync(target.Id, sender, cancellationToken);
        return new(SendFriendRequestOutcome.Success,
            FriendMapper.ToSentDto(result.Request ?? throw new InvalidOperationException("Friend request was not returned.")));
    }

    public async Task<bool> HandleAsync(AcceptFriendRequestCommand command, CancellationToken cancellationToken = default)
    {
        var accepted = await repository.UpdateRequestStateAsync(command.SenderId, userContext.UserId, InvitationState.Accepted, cancellationToken);
        if (accepted)
            cache.AddFriends(command.SenderId, userContext.UserId);
        return accepted;
    }

    public Task<bool> HandleAsync(DeclineFriendRequestCommand command, CancellationToken cancellationToken = default)
        => repository.UpdateRequestStateAsync(command.SenderId, userContext.UserId, InvitationState.Declined, cancellationToken);

    public Task<bool> HandleAsync(RevokeFriendRequestCommand command, CancellationToken cancellationToken = default)
        => repository.UpdateRequestStateAsync(userContext.UserId, command.TargetId, InvitationState.Revoked, cancellationToken);
}
