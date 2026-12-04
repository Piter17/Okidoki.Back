using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Authorization;

public sealed class SysOperatorRequirement : IAuthorizationRequirement;

public sealed class SysOperatorAuthorizationHandler(UserManager<Identity> userManager)
    : AuthorizationHandler<SysOperatorRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        SysOperatorRequirement requirement
    )
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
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
            && await userManager.IsInRoleAsync(user, nameof(SystemRole.SysOperator))
        )
        {
            context.Succeed(requirement);
        }
    }
}
