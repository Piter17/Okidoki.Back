using Microsoft.AspNetCore.Mvc.Filters;

namespace Okidoki.Api.Filters;

public class GuildContextFilter : IActionFilter
{
    public void OnActionExecuted(ActionExecutedContext context) { }

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var services = context.HttpContext.RequestServices;
        var operationContext = services
                .GetRequiredService<IGuildContext>();

        var cache = services
                .GetRequiredService<IOnlineCache>();

        var userContext = services
                .GetRequiredService<IUserContext>();

        var guildId = (long?)context.ActionArguments?["guildId"];
        var channelId = (long?)context.ActionArguments?["channelId"];

    }

}
