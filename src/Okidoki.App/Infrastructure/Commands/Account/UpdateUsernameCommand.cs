namespace Okidoki.App.Infrastructure.Commands.Account;

public sealed record UpdateUsernameCommand(string Username) : ICommand<bool>;
