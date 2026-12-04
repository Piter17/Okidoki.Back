using Okidoki.App.Infrastructure.Commands.Friend;

namespace Okidoki.App.Exceptions;

public sealed class FriendRequestValidationException(SendFriendRequestOutcome outcome, string message)
    : Exception(message)
{
    public SendFriendRequestOutcome Outcome { get; } = outcome;
}
