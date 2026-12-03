using Okidoki.Domain.Authorization;

namespace Okidoki.App.Exceptions;

public sealed class GuildPermissionDeniedException(GuildPermissions permission)
    : Exception($"The user does not have the '{permission}' permission.")
{
    public GuildPermissions Permission { get; } = permission;
}
