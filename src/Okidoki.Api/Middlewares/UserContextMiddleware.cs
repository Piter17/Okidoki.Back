using Okidoki.App.Services;
using System.Security.Claims;

namespace Okidoki.Api.Middlewares;

public class UserContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext, IUserContext userContext)
    {
        var user = httpContext.User;

        if (user?.Identity?.IsAuthenticated is true)
        {
            if (userContext is UserContext context)
            {
                var id = user.FindFirst(ClaimTypes.NameIdentifier)!.Value;
                context.UserId = long.Parse(id);
            }
        }

        await next(httpContext);
    }
}

