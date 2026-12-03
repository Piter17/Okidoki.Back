using Okidoki.Domain.Entities;

namespace Okidoki.Domain.Authorization;

public sealed class GuildHierarchyPolicy(
    long ownerId,
    GuildMembership actor,
    IReadOnlyList<GuildMembership> memberships,
    IReadOnlyList<GuildRole> roles
)
{
    private bool IsOwner => actor.UserId == ownerId;
    private int ActorPriority => HighestPriority(actor);

    public bool CanLeave => !IsOwner;
    public bool CanCreateRole =>
        HasPermission(GuildPermissions.Administrator) && (IsOwner || ActorPriority > 0);

    public bool HasPermission(GuildPermissions permission)
    {
        var permissions = actor.Roles.Aggregate(
            roles.Single(role => role.IsEveryone).Permissions,
            (current, role) => current | role.Permissions
        );
        return IsOwner
            || (permissions & GuildPermissions.Administrator) != 0
            || (permissions & permission) == permission;
    }

    public bool CanKick(long targetId)
    {
        var target = memberships.SingleOrDefault(member => member.UserId == targetId);
        return target is not null
            && actor.UserId != targetId
            && HasPermission(GuildPermissions.KickUser)
            && CanManageMember(target);
    }

    private bool CanManageMember(GuildMembership target) =>
        target.UserId != ownerId && (IsOwner || ActorPriority > HighestPriority(target));

    public bool CanManageRole(long roleId, bool self = false)
    {
        var role = roles.SingleOrDefault(role => role.Id == roleId);
        return role is not null
            && !role.IsEveryone
            && ((!self && IsOwner) || role.Priority < ActorPriority);
    }

    public bool CanChangeMemberRole(long targetId, long roleId)
    {
        var target = memberships.SingleOrDefault(member => member.UserId == targetId);
        return target is not null && CanChangeMemberRole(target, roleId);
    }

    public bool CanChangeMemberRole(GuildMembership target, long roleId) =>
        target.UserId == actor.UserId
            ? CanManageRole(roleId, self: true)
            : CanManageMember(target) && CanManageRole(roleId);

    public bool CanPlaceRoleAt(List<GuildRole> orderedRoles, int index)
    {
        if (IsOwner)
            return true;
        var topRole = actor.Roles.MaxBy(role => role.Priority);
        if (topRole is null)
            return false;
        var topIndex = orderedRoles.FindIndex(role => role.Id == topRole.Id);
        return topIndex >= 0 && index > topIndex;
    }

    private static int HighestPriority(GuildMembership membership) =>
        membership.Roles.Select(role => role.Priority).DefaultIfEmpty(0).Max();
}

