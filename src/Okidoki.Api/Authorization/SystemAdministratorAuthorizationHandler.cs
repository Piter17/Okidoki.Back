using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using System.Security.Claims;

namespace Okidoki.Api.Authorization;

public sealed class SystemAdministratorRequirement : IAuthorizationRequirement;

public sealed class SystemAdministratorAuthorizationHandler(
    UserManager<Identity> userManager
) : AuthorizationHandler<SystemAdministratorRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        SystemAdministratorRequirement requirement
    )
    {
        var userId =
            context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue("sub");
        if (
            string.IsNullOrWhiteSpace(userId)
            || !long.TryParse(userId, out var parsedUserId)
            || parsedUserId <= 0
        )
        {
            return;
        }

        var user = await userManager.FindByIdAsync(userId);
        if (
            user is not null
            && await userManager.IsInRoleAsync(user, SystemRoles.Administrator)
        )
        {
            context.Succeed(requirement);
        }
    }
}
