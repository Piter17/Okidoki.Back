using Microsoft.AspNetCore.SignalR;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;

namespace Okidoki.Api.Hubs;

public sealed class HubUserContextAccessor
{
    private readonly AsyncLocal<IUserContext?> current = new();

    public IUserContext? Current
    {
        get => current.Value;
        set => current.Value = value;
    }
}

public sealed class HubAwareUserContext(HubUserContextAccessor accessor, UserContext fallback) : IUserContext
{
    public long UserId
    {
        get => (accessor.Current ?? fallback).UserId;
        set => (accessor.Current ?? fallback).UserId = value;
    }
}

public sealed class UserContextHubFilter(HubUserContextAccessor accessor) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var caller = invocationContext.Context;
        if (caller.User?.Identity?.IsAuthenticated != true
            || !long.TryParse(caller.UserIdentifier, out var userId))
        {
            throw new HubException("An authenticated user with a valid identifier is required.");
        }

        // LiteBus creates a separate scope; the async context follows this invocation into it.
        var previous = accessor.Current;
        accessor.Current = new UserContext { UserId = userId };
        try
        {
            return await next(invocationContext);
        }
        finally
        {
            accessor.Current = previous;
        }
    }
}
