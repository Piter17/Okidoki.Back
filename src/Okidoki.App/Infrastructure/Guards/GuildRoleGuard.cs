using LiteBus.Messaging.Abstractions;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Infrastructure.Guards;

internal sealed record ResolvedGuildRole(long? GuildId);

public sealed class GuildRoleGuard<TOperation>(
    IUserContext userContext,
    IGuildRepository guildRepository,
    IGuildAuthorizationService authorization,
    IExecutionContext executionContext) : IMessageGuard<TOperation>
    where TOperation : IGuildRoleOperation
{
    public async Task<Verdict> DecideAsync(TOperation message, CancellationToken cancellationToken = default)
    {
        var permissions = GuildGuardAuthorization.GetPermissions<TOperation>();
        var guildId = await guildRepository.GetRoleGuildIdAsync(message.RoleId, cancellationToken);
        if (guildId is null)
        {
            executionContext.Data.Set(new ResolvedGuildRole(null));
            return Verdict.Allow;
        }

        var verdict = await GuildGuardAuthorization.DecideAsync(
            authorization, userContext.UserId, guildId.Value, permissions,
            $"User has no access for role {message.RoleId}.", cancellationToken);
        if (!verdict.IsDenied)
            executionContext.Data.Set(new ResolvedGuildRole(guildId));
        return verdict;
    }
}
