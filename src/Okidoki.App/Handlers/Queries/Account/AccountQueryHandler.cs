using Microsoft.AspNetCore.Identity;
using Okidoki.App.Infrastructure.Queries.Account;

namespace Okidoki.App.Handlers.Queries.Account;

public sealed class AccountQueryHandler(
    UserManager<Identity> userManager,
    IUserContext userContext
) : IQueryHandler<GetCurrentIdentityQuery, IdentityDto?>
{
    public async Task<IdentityDto?> HandleAsync(
        GetCurrentIdentityQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var user = await userManager.FindByIdAsync(userContext.UserId.ToString());
        if (user is null)
            return null;

        var roleNames = await userManager.GetRolesAsync(user);
        var systemRoles = roleNames.Select(ParseSystemRole).ToList();

        return new IdentityDto
        {
            UserId = user.Id,
            Email = await userManager.GetEmailAsync(user),
            IsEmailConfirmed = await userManager.IsEmailConfirmedAsync(user),
            SystemRoles = systemRoles,
        };
    }

    private static SystemRole ParseSystemRole(string roleName)
    {
        if (
            Enum.TryParse<SystemRole>(roleName, ignoreCase: false, out var role)
            && Enum.IsDefined(role)
        )
        {
            return role;
        }

        throw new InvalidOperationException($"Unknown system role '{roleName}'.");
    }
}
