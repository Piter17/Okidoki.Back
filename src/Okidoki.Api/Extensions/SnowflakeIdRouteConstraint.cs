namespace Okidoki.Api.Extensions;

public class SnowflakeIdRouteConstraint : IRouteConstraint
{
    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        if (values.TryGetValue(routeKey, out var value) && value is string stringValue)
        {
            return long.TryParse(stringValue, out _);
        }

        return false;
    }
}
