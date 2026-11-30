using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.App.Services;

public sealed class GuildInvitationService(
    IGuildRepository guildRepository,
    IGuildInvitationRepository invitations,
    IGuildMutationTransaction transactions,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier) : IGuildInvitationService
{
    public Task<GuildInvitation?> GetInvitationAsync(string invitationCode, CancellationToken cancellationToken = default)
        => invitations.GetInvitationAsync(invitationCode, cancellationToken);

    public async Task<Guild?> AcceptInvitationAsync(long userId, string invitationCode, CancellationToken cancellationToken = default)
    {
        if (await invitations.FindGuildIdAsync(invitationCode, cancellationToken) is not long guildId)
            return null;

        var (guild, joined) = await transactions.ExecuteAsync<(Guild?, bool)>(guildId, async ct =>
        {
            if (await invitations.FindValidInvitationIdAsync(guildId, invitationCode, ct) is not long invitationId)
                return (null, false);

            var isMember = await guildRepository.IsMemberAsync(userId, guildId, ct);
            if (!isMember)
            {
                if (!await invitations.TryConsumeUseAsync(invitationId, ct))
                    return (null, false);

                await guildRepository.AddMembershipAsync(new GuildMembership
                {
                    GuildId = guildId,
                    UserId = userId,
                    Roles = [],
                }, ct);
            }

            var guild = await guildRepository.GetByIdAsync(guildId, ct)
                ?? throw new InvalidOperationException($"Guild {guildId} not found while accepting its invitation.");
            return (guild, !isMember);
        }, cancellationToken);

        if (guild is not null && joined)
        {
            onlineCache.AddUserToGuild(guildId, userId);
            await realTimeNotifier.JoinGuildAsync(userId, guild, cancellationToken);
        }
        return guild;
    }
}
