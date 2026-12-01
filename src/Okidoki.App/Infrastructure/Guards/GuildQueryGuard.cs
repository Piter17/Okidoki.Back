using System.Reflection;
using LiteBus.Messaging.Abstractions;
using Okidoki.App.Exceptions;
using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.App.Infrastructure.Guards;

public class GuildChannelGuard<TOperation>(
    IUserContext userContext,
    IRealTimeRecipientSource recipientSource,
    IGuildAuthorizationService authorization
) : IMessageGuard<TOperation>
    where TOperation : IGuildChannelOperation
{
    public async Task<Verdict> DecideAsync(
        TOperation message,
        CancellationToken cancellationToken = default
    )
    {
        var channelId = message.ChannelId;
        var userId = userContext.UserId;

        var permissions = GuildGuardAuthorization.GetPermissions(message);

        var guildId = await recipientSource.GetGuildIdForChannelAsync(channelId, cancellationToken);
        if (guildId is null)
            return Verdict.Deny($"User has no access for channel {channelId}.");

        return await GuildGuardAuthorization.DecideAsync(
            authorization,
            userId,
            guildId.Value,
            permissions,
            $"User has no access for channel {channelId}.",
            cancellationToken
        );
    }
}

public class GuildAdministrativeGuard<TOperation>(
    IUserContext userContext,
    IGuildAuthorizationService authorization
) : IMessageGuard<TOperation>
    where TOperation : IGuildAdministrativeOperation
{
    public Task<Verdict> DecideAsync(
        TOperation message,
        CancellationToken cancellationToken = default
    )
    {
        var permissions = GuildGuardAuthorization.GetPermissions(message);
        return GuildGuardAuthorization.DecideAsync(
            authorization,
            userContext.UserId,
            message.GuildId,
            permissions,
            $"User has no access for guild {message.GuildId}.",
            cancellationToken
        );
    }
}

internal static class GuildGuardAuthorization
{
    // LiteBus may close open generic guards over a base interface, so read the concrete message type.
    public static GuildPermissions GetPermissions(object message) =>
        message.GetType().GetCustomAttribute<RequiresPermissionAttribute>()?.Permissions
        ?? throw new InvalidOperationException(
            $"{message.GetType().Name} must declare required permissions."
        );

    public static async Task<Verdict> DecideAsync(
        IGuildAuthorizationService authorization,
        long userId,
        long guildId,
        GuildPermissions permissions,
        string denialMessage,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await authorization.EnsurePermissionAsync(
                userId,
                guildId,
                permissions,
                cancellationToken
            );
            return Verdict.Allow;
        }
        catch (GuildPermissionDeniedException)
        {
            return Verdict.Deny(denialMessage);
        }
        catch (UnauthorizedAccessException)
        {
            return Verdict.Deny(denialMessage);
        }
    }
}

