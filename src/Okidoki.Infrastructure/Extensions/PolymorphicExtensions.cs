using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Okidoki.Domain.Entities;

namespace Okidoki.Infrastructure.Extensions;

public static class GuildEventTypeX
{
    public static Type ToEntityType(this GuildEventType type) =>
        type switch
        {
            GuildEventType.ChannelCreated => typeof(ChannelAddedEvent),
            GuildEventType.ChannelRemoved => typeof(ChannelRemovedEvent),
            GuildEventType.UserKicked => typeof(UserKickedEvent),
            GuildEventType.UserLeft => typeof(UserLeaveEvent),
            GuildEventType.UserJoined => typeof(UserJoinEvent),
            GuildEventType.RoleAssign => typeof(AssignRoleEvent),
            GuildEventType.RoleUnassign => typeof(UnassignRoleEvent),
            GuildEventType.RoleCreated => typeof(CreateRoleEvent),
            GuildEventType.RoleRemoved => typeof(RemoveRoleEvent),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

    public static DiscriminatorBuilder<GuildEventType> RegisterAll(
        this DiscriminatorBuilder<GuildEventType> builder
    )
    {
        var values = Enum.GetValues<GuildEventType>();
        foreach (var i in values)
        {
            builder.HasValue(i.ToEntityType(), i);
        }
        return builder;
    }
}

