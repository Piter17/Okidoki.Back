using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;

namespace Okidoki.App.Infrastructure.Guards;

internal sealed record RoleAssignment(GuildRole Role, GuildMembership Member);

internal sealed record RoleOrder(List<GuildRole> Roles);

public sealed class GuildHierarchyGuard(
    IGuildRoleRepository roles,
    IGuildMutationTransaction transaction,
    IUserContext user,
    IGuildAuthorizationService authorization,
    IExecutionContext execution
)
    : ICommandGuard<CreateGuildRoleCommand>,
        ICommandGuard<RemoveGuildRoleCommand>,
        ICommandGuard<MoveGuildRoleCommand>,
        ICommandGuard<AssignGuildRoleCommand>,
        ICommandGuard<UnassignGuildRoleCommand>,
        ICommandGuard<KickGuildUserCommand>,
        ICommandGuard<LeaveGuildCommand>
{
    public Task<Verdict> DecideAsync(
        CreateGuildRoleCommand command,
        CancellationToken ct = default
    ) => PrepareAsync(command.GuildId, null, null, (policy, _) => policy.CanCreateRole, ct);

    public Task<Verdict> DecideAsync(LeaveGuildCommand command, CancellationToken ct = default) =>
        PrepareAsync(
            command.GuildId,
            user.UserId,
            null,
            (policy, state) =>
                policy.CanLeave && Pass(state.Members.Single(x => x.UserId == user.UserId)),
            ct
        );

    public Task<Verdict> DecideAsync(
        KickGuildUserCommand command,
        CancellationToken ct = default
    ) =>
        PrepareAsync(
            command.GuildId,
            command.UserId,
            null,
            (policy, state) =>
                policy.CanKick(command.UserId)
                && Pass(state.Members.Single(x => x.UserId == command.UserId)),
            ct
        );

    public Task<Verdict> DecideAsync(
        RemoveGuildRoleCommand command,
        CancellationToken ct = default
    ) =>
        PrepareRoleAsync(
            command,
            null,
            command.RoleId,
            (policy, state, role) =>
                state
                    .Members.Where(member => member.Roles.Any(x => x.Id == role.Id))
                    .All(member => policy.CanChangeMemberRole(member, role.Id)) && Pass(role),
            ct
        );

    public Task<Verdict> DecideAsync(
        AssignGuildRoleCommand command,
        CancellationToken ct = default
    ) => PrepareAssignmentAsync(command, command.UserId, false, ct);

    public Task<Verdict> DecideAsync(
        UnassignGuildRoleCommand command,
        CancellationToken ct = default
    ) => PrepareAssignmentAsync(command, command.UserId, true, ct);

    private Task<Verdict> PrepareAssignmentAsync(
        IGuildRoleOperation command,
        long target,
        bool requireAssigned,
        CancellationToken ct
    ) =>
        PrepareRoleAsync(
            command,
            target,
            null,
            (policy, state, role) =>
            {
                var member = state.Members.SingleOrDefault(x => x.UserId == target);
                return member is not null
                    && policy.CanChangeMemberRole(member, role.Id)
                    && (!requireAssigned || member.Roles.Any(x => x.Id == role.Id))
                    && Pass(new RoleAssignment(role, member));
            },
            ct
        );

    public Task<Verdict> DecideAsync(
        MoveGuildRoleCommand command,
        CancellationToken ct = default
    ) =>
        PrepareRoleAsync(
            command,
            null,
            null,
            (policy, state, role) =>
            {
                var order = state.Roles;
                order.Remove(role);
                var index = 0;
                if (command.BelowRoleId is long below)
                {
                    var anchor = order.FindIndex(x => x.Id == below && !x.IsEveryone);
                    if (anchor < 0)
                        return false;
                    index = anchor + 1;
                }
                order.Insert(index, role);
                return policy.CanPlaceRoleAt(order, index) && Pass(new RoleOrder(order));
            },
            ct
        );

    private async Task<Verdict> PrepareRoleAsync(
        IGuildRoleOperation command,
        long? targetId,
        long? affectedRoleId,
        Func<GuildHierarchyPolicy, GuildHierarchyState, GuildRole, bool> decide,
        CancellationToken ct
    )
    {
        var guildId = await roles.GetRoleGuildIdAsync(command.RoleId, ct);
        if (guildId is null)
            return Verdict.Deny("Guild role not found.");
        var access = await GuildGuardAuthorization.DecideAsync(
            authorization,
            user.UserId,
            guildId.Value,
            GuildGuardAuthorization.GetPermissions(command),
            "Guild role access denied.",
            ct
        );
        if (access.IsDenied)
            return access;
        return await PrepareAsync(
            guildId.Value,
            targetId,
            affectedRoleId,
            (policy, state) =>
                policy.HasPermission(GuildPermissions.Administrator)
                && policy.CanManageRole(command.RoleId)
                && decide(policy, state, state.Roles.Single(x => x.Id == command.RoleId)),
            ct
        );
    }

    private async Task<Verdict> PrepareAsync(
        long guildId,
        long? targetId,
        long? affectedRoleId,
        Func<GuildHierarchyPolicy, GuildHierarchyState, bool> decide,
        CancellationToken ct
    )
    {
        var approved = await transaction.PrepareAsync(
            guildId,
            async token =>
            {
                var state = await roles.LoadHierarchyAsync(
                    guildId,
                    user.UserId,
                    targetId,
                    affectedRoleId,
                    token
                );
                var actor = state?.Members.SingleOrDefault(x => x.UserId == user.UserId);
                return state is not null
                    && actor is not null
                    && decide(
                        new GuildHierarchyPolicy(state.OwnerId, actor, state.Members, state.Roles),
                        state
                    );
            },
            ct
        );
        return approved
            ? Verdict.Allow
            : Verdict.Deny("Guild hierarchy does not allow this operation.");
    }

    private bool Pass<T>(T value)
        where T : class
    {
        execution.Data.Set(value);
        return true;
    }
}

