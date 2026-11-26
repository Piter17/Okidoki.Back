using Microsoft.AspNetCore.Identity;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Controllers;

public class UserController(UserManager<Identity> userManager,
    IUserService userService,
    IEventMediator eventMediator) 
        : BaseController
{
    [HttpGet()]
    public async Task<Results<Ok<IdentityDto>, NotFound>> GetMe()
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(new IdentityDto()
        {
            Email = await userManager.GetEmailAsync(user) ?? null,
            UserId = long.Parse(await userManager.GetUserIdAsync(user) ?? throw new NotSupportedException("Users must have an id.")),
            IsEmailConfirmed = await userManager.IsEmailConfirmedAsync(user),
        });
    }

    [HttpPatch("SetUserName")]
    public async Task<Results<NoContent, NotFound>> UpdateUsername(
        [FromQuery] string username,
        CancellationToken cancellationToken)
    {
        var user = await userService.UpdateUsernameAsync(CurrentUserId!.Value, username, cancellationToken);
        return user is null ? TypedResults.NotFound() : TypedResults.NoContent();
    }
}