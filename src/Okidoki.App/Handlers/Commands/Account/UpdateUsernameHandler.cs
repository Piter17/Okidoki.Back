using Okidoki.App.Infrastructure.Commands.Account;

namespace Okidoki.App.Handlers.Commands.Account;

public sealed class UpdateUsernameHandler(
    IUserService userService,
    IUserContext userContext
) : ICommandHandler<UpdateUsernameCommand, bool>
{
    public async Task<bool> HandleAsync(
        UpdateUsernameCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var user = await userService.UpdateUsernameAsync(
            userContext.UserId,
            command.Username,
            cancellationToken
        );
        return user is not null;
    }
}
