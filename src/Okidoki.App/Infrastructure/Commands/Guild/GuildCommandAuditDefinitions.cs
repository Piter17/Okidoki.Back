using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;
using static Okidoki.App.Infrastructure.Audit.AuditDeclarations;

namespace Okidoki.App.Infrastructure.Commands.Guild;

public sealed class GuildCommandAuditDefinitions
    : IAuditDefinition<CreateGuildCommand>,
        IAuditDefinition<AcceptGuildInvitationCommand>,
        IAuditDefinition<LeaveGuildCommand>,
        IAuditDefinition<CreateGuildInvitationCommand>,
        IAuditDefinition<KickGuildUserCommand>,
        IAuditDefinition<CreateGuildChannelCommand>,
        IAuditDefinition<RemoveGuildChannelCommand>,
        IAuditDefinition<CreateGuildRoleCommand>,
        IAuditDefinition<RemoveGuildRoleCommand>,
        IAuditDefinition<AssignGuildRoleCommand>,
        IAuditDefinition<UnassignGuildRoleCommand>,
        IAuditDefinition<MoveGuildRoleCommand>,
        IAuditDefinition<UpdateGuildNameCommand>,
        IAuditDefinition<UpdateGuildImageCommand>
{
    AuditDeclaration IAuditDefinition<CreateGuildCommand>.Audit =>
        Audited("guild.create", AuditCategories.Guild, AuditTargets.Guild);

    // The invitation code is a bearer secret, so it is deliberately not recorded as the target.
    AuditDeclaration IAuditDefinition<AcceptGuildInvitationCommand>.Audit =>
        Audited("guild.invitation.accept", AuditCategories.Guild, AuditTargets.Guild);

    AuditDeclaration IAuditDefinition<LeaveGuildCommand>.Audit =>
        Guild<LeaveGuildCommand>("guild.leave");

    AuditDeclaration IAuditDefinition<CreateGuildInvitationCommand>.Audit =>
        Guild<CreateGuildInvitationCommand>("guild.invitation.create");

    AuditDeclaration IAuditDefinition<KickGuildUserCommand>.Audit =>
        Audited<KickGuildUserCommand>(
            "guild.member.kick",
            AuditCategories.Guild,
            AuditTargets.GuildMember,
            x => Pair(x.GuildId, x.UserId)
        );

    AuditDeclaration IAuditDefinition<CreateGuildChannelCommand>.Audit =>
        Guild<CreateGuildChannelCommand>("guild.channel.create");

    AuditDeclaration IAuditDefinition<RemoveGuildChannelCommand>.Audit =>
        Audited<RemoveGuildChannelCommand>(
            "guild.channel.remove",
            AuditCategories.Guild,
            AuditTargets.Channel,
            x => x.ChannelId
        );

    AuditDeclaration IAuditDefinition<CreateGuildRoleCommand>.Audit =>
        Guild<CreateGuildRoleCommand>("guild.role.create");

    AuditDeclaration IAuditDefinition<RemoveGuildRoleCommand>.Audit =>
        Role<RemoveGuildRoleCommand>("guild.role.remove");

    AuditDeclaration IAuditDefinition<AssignGuildRoleCommand>.Audit =>
        Audited<AssignGuildRoleCommand>(
            "guild.role.assign",
            AuditCategories.Guild,
            AuditTargets.RoleMember,
            x => Pair(x.RoleId, x.UserId)
        );

    AuditDeclaration IAuditDefinition<UnassignGuildRoleCommand>.Audit =>
        Audited<UnassignGuildRoleCommand>(
            "guild.role.unassign",
            AuditCategories.Guild,
            AuditTargets.RoleMember,
            x => Pair(x.RoleId, x.UserId)
        );

    AuditDeclaration IAuditDefinition<MoveGuildRoleCommand>.Audit =>
        Role<MoveGuildRoleCommand>("guild.role.move");

    AuditDeclaration IAuditDefinition<UpdateGuildNameCommand>.Audit =>
        Guild<UpdateGuildNameCommand>("guild.profile.rename");

    AuditDeclaration IAuditDefinition<UpdateGuildImageCommand>.Audit =>
        Guild<UpdateGuildImageCommand>("guild.profile.image");
}
