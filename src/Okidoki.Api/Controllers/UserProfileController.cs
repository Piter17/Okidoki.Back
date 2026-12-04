using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Identity;
using Okidoki.App.Infrastructure.Commands.UserProfile;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Controllers;

public class UserProfileController(
    IUserProfileService userProfileService,
    IEventMediator eventMediator,
    ICommandMediator commands
) : BaseController
{
    [HttpGet()]
    public async Task<Ok<UserProfileDto>> Get(CancellationToken cancellationToken = default)
    {
        var entity = await userProfileService.GetUserProfileAsync(
            CurrentUserId!.Value,
            cancellationToken
        );
        return TypedResults.Ok(UserProfileMapper.ToDto(entity!));
    }

    [HttpGet("{userId:SnowflakeId}")]
    public async Task<Results<Ok<UserProfileDto>, NotFound>> GetByUserId(
        [FromRoute] SnowflakeId? userId = null,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await userProfileService.GetUserProfileAsync(
            userId ?? CurrentUserId!.Value,
            cancellationToken
        );
        if (entity is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(UserProfileMapper.ToDto(entity));
    }

    [HttpPatch("profile")]
    public async Task<Results<Ok<UserProfileDto>, NotFound>> UpdateProfile(
        [FromBody] UpdateUserProfileRequest request,
        CancellationToken cancellationToken
    )
    {
        var entity = await userProfileService.UpdateProfileAsync(
            CurrentUserId!.Value,
            request,
            cancellationToken
        );
        return entity is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(UserProfileMapper.ToDto(entity));
    }

    [HttpPatch("SetAvatar")]
    public async Task<Results<Ok<UserProfileDto>, NotFound, BadRequest<string>>> UpdateAvatar(
        IFormFile avatar,
        CancellationToken cancellationToken
    )
    {
        await using var content = avatar.OpenReadStream();
        var profile = await commands.SendAsync(
            new UpdateAvatarCommand(content, avatar.FileName, avatar.ContentType, avatar.Length),
            cancellationToken
        );
        return profile is null ? TypedResults.NotFound() : TypedResults.Ok(profile);
    }
}

