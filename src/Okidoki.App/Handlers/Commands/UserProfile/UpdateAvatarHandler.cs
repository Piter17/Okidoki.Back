using Okidoki.App.Infrastructure.Commands.UserProfile;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.UserProfile;

public sealed class UpdateAvatarHandler(
    IUserProfileService profiles,
    IUserContext userContext) : ICommandHandler<UpdateAvatarCommand, UserProfileDto?>
{
    public async Task<UserProfileDto?> HandleAsync(UpdateAvatarCommand command, CancellationToken cancellationToken = default)
    {
        var user = await profiles.UpdateAvatarAsync(
            userContext.UserId, command.Image, command.FileName, command.ContentType, cancellationToken);
        return user is null ? null : UserProfileMapper.ToDto(user);
    }
}
