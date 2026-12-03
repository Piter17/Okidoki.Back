namespace Okidoki.App.Interfaces.Repositories;

public interface IGuildInvitationRepository
{
    Task AddInvitationAsync(GuildInvitation invitation, CancellationToken cancellationToken);
    Task<GuildInvitation?> GetInvitationAsync(string code, CancellationToken cancellationToken);
    Task<long?> FindGuildIdAsync(string code, CancellationToken cancellationToken);
    Task<long?> FindValidInvitationIdAsync(long guildId, string code, CancellationToken cancellationToken);
    Task<bool> TryConsumeUseAsync(long invitationId, CancellationToken cancellationToken);
}
