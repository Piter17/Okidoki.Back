using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Commands.Guild;

public sealed class GuildMembershipHandler(
    IGuildRepository repository,
    IGuildMutationTransaction transactions,
    IGuildInvitationService guildService,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IUserContext userContext,
    IExecutionContext execution
)
    : ICommandHandler<AcceptGuildInvitationCommand, GuildDto?>,
        ICommandHandler<LeaveGuildCommand, bool>,
        ICommandHandler<KickGuildUserCommand, bool>
{
    public async Task<GuildDto?> HandleAsync(
        AcceptGuildInvitationCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var guild = await guildService.AcceptInvitationAsync(
            userContext.UserId,
            command.InvitationCode,
            cancellationToken
        );
        return guild is null ? null : GuildMapper.ToDto(guild);
    }

    public Task<bool> HandleAsync(
        LeaveGuildCommand command,
        CancellationToken cancellationToken = default
    ) => RemoveMemberAsync(cancellationToken);

    public Task<bool> HandleAsync(
        KickGuildUserCommand command,
        CancellationToken cancellationToken = default
    ) => RemoveMemberAsync(cancellationToken);

    private async Task<bool> RemoveMemberAsync(CancellationToken cancellationToken)
    {
        var member = execution.Data.Get<GuildMembership>();
        repository.RemoveMembership(member);
        await transactions.CommitAsync(cancellationToken);
        onlineCache.RemoveUserFromGuild(member.GuildId, member.UserId);
        await realTimeNotifier.LeaveGuildAsync(member.UserId, member.GuildId, cancellationToken);
        return true;
    }
}

