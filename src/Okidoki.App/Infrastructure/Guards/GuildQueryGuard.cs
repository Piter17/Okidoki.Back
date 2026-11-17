using LiteBus.Messaging.Abstractions;
using Okidoki.App.Exceptions;
using System.Reflection;

namespace Okidoki.App.Infrastructure.Guards;

public class GuildChannelGuard<TOperation>(
    IUserContext userContext,
    IOnlineCache onlineCache,
    IGuildAuthorizationService authorization) : IMessageGuard<TOperation>
        where TOperation : IGuildOperation
{
    public async Task<Verdict> DecideAsync(TOperation message, CancellationToken cancellationToken = default)
    {
        var channelId = message.ChannelId;
        var userId = userContext.UserId;

        var permissions = typeof(TOperation)
            .GetCustomAttribute<RequiresPermissionAttribute>()?.Permissions
                ?? throw new InvalidOperationException($"{typeof(TOperation).Name} must declare required permissions.");

        var guild = onlineCache.GetGuildByChannelId(channelId);
        if (guild is null)
            return Verdict.Deny($"User has no access for channel {channelId}.");

        try
        {
            await authorization.EnsurePermissionAsync(userId, guild.GuildId, permissions, cancellationToken);
            return Verdict.Allow;
        }
        catch (GuildPermissionDeniedException)
        {
            return Verdict.Deny($"User has no access for channel {channelId}.");
        }
        catch (UnauthorizedAccessException)
        {
            return Verdict.Deny($"User has no access for channel {channelId}.");
        }
    }
}
