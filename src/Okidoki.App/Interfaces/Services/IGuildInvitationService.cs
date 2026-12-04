namespace Okidoki.App.Interfaces.Services;

public interface IGuildInvitationService
{
    Task<GuildInvitation?> GetInvitationAsync(string invitationCode, CancellationToken cancellationToken = default);
    Task<Guild?> AcceptInvitationAsync(long userId, string invitationCode, CancellationToken cancellationToken = default);
}
