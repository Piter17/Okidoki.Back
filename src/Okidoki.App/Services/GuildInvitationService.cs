using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.App.Services;

public sealed class GuildInvitationService(
    IGuildRepository guildRepository,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier) : IGuildInvitationService
{
    public Task<GuildInvitation?> GetInvitationAsync(string invitationCode, CancellationToken cancellationToken = default)
        => guildRepository.GetInvitationAsync(invitationCode, cancellationToken);

    public async Task<Guild?> AcceptInvitationAsync(long userId, string invitationCode, CancellationToken cancellationToken = default)
    {
        var invitation = await guildRepository.GetInvitationFullAsync(invitationCode, cancellationToken);
        if (invitation?.Guild is null)
            return null;

        if (invitation.Guild.GuildUsers.Any(x => x.UserId == userId))
            return invitation.Guild;

        await guildRepository.AddMembershipAsync(new GuildMembership
        {
            GuildId = invitation.GuildId,
            UserId = userId,
            Roles = []
        }, cancellationToken);

        onlineCache.AddUserToGuild(invitation.GuildId, userId);
        var addedGuild = await guildRepository.GetByIdAsync(invitation.GuildId, cancellationToken);
        if (addedGuild is not null)
            await realTimeNotifier.JoinGuildAsync(userId, addedGuild, cancellationToken);

        await guildRepository.IncrementInvitationUsesAsync(invitation.Id);
        return await guildRepository.GetByIdAsync(invitation.GuildId, cancellationToken);
    }
}
