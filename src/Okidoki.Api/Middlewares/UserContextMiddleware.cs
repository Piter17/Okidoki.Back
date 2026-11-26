using System.Security.Claims;

namespace Okidoki.Api.Middlewares;

public class UserContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext, IUserContext userContext)
    {
        var user = httpContext.User;

        if (user?.Identity?.IsAuthenticated is true)
        {
            var id = user.FindFirst(ClaimTypes.NameIdentifier)!.Value;
            userContext.UserId = long.Parse(id);
        }

        await next(httpContext);
    }
}

