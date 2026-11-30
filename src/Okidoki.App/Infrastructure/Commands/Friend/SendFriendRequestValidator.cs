using LiteBus.Messaging.Abstractions;
using Okidoki.App.Exceptions;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Infrastructure.Commands.Friend;

public sealed record SendFriendRequestContext(FriendPair Pair, User Target);

public sealed class SendFriendRequestValidator(
    IUserRepository users,
    IFriendRepository friends,
    IUserContext userContext,
    IExecutionContext executionContext)
    : ICommandValidator<SendFriendRequestByIdCommand>,
      ICommandValidator<SendFriendRequestByUsernameCommand>
{
    public async Task<Validity> ValidateAsync(SendFriendRequestByIdCommand command, CancellationToken cancellationToken = default)
        => await ValidateTargetAsync(await users.GetUserAsync(command.TargetId, cancellationToken), cancellationToken);

    public async Task<Validity> ValidateAsync(SendFriendRequestByUsernameCommand command, CancellationToken cancellationToken = default)
        => await ValidateTargetAsync(await users.GetByUsernameAsync(command.Username, cancellationToken), cancellationToken);

    private async Task<Validity> ValidateTargetAsync(User? target, CancellationToken cancellationToken)
    {
        if (target is null)
            throw new FriendRequestValidationException(SendFriendRequestOutcome.TargetNotFound, "The target user does not exist.");
        if (target.Id == userContext.UserId)
            throw new FriendRequestValidationException(SendFriendRequestOutcome.Self, "A user cannot send a friend request to themselves.");

        var pair = new FriendPair(userContext.UserId, target.Id);
        if (await friends.AreFriendsAsync(pair, cancellationToken))
            throw new FriendRequestValidationException(SendFriendRequestOutcome.AlreadyFriends, "The users are already friends.");

        executionContext.Data.Set(new SendFriendRequestContext(pair, target));
        return Validity.Valid;
    }
}
