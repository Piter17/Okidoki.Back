namespace Okidoki.App.Infrastructure.Commands.Friend;

public enum SendFriendRequestOutcome
{
    Success,
    TargetNotFound,
    Self,
    AlreadyFriends,
}

public sealed record SendFriendRequestResult(SendFriendRequestOutcome Outcome, SentRequestDto? Request = null);

public sealed record SendFriendRequestByIdCommand(long TargetId) : ICommand<SendFriendRequestResult>;
public sealed record SendFriendRequestByUsernameCommand(string Username) : ICommand<SendFriendRequestResult>;
public sealed record RevokeFriendRequestCommand(long TargetId) : ICommand<bool>;
public sealed record AcceptFriendRequestCommand(long SenderId) : ICommand<bool>;
public sealed record DeclineFriendRequestCommand(long SenderId) : ICommand<bool>;
