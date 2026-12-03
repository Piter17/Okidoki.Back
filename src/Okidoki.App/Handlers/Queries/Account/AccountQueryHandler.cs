using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Okidoki.App.Infrastructure.Queries.Account;
using Okidoki.Domain.Entities;

namespace Okidoki.App.Handlers.Queries.Account;

public sealed class AccountQueryHandler(
    UserManager<Identity> userManager,
    RoleManager<ApplicationRole> roleManager,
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
        var roles = await roleManager
            .Roles.Where(role => roleNames.Contains(role.Name!))
            .ToListAsync(cancellationToken);

        return new IdentityDto
        {
            UserId = user.Id,
            Email = await userManager.GetEmailAsync(user),
            IsEmailConfirmed = await userManager.IsEmailConfirmedAsync(user),
            Roles = roles,
        };
    }
}
