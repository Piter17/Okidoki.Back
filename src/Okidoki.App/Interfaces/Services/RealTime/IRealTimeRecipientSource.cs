namespace Okidoki.App.Interfaces.Services.RealTime;

public interface IRealTimeRecipientSource
{
    Task<long?> GetGuildIdForChannelAsync(
        long channelId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> GetGuildMemberIdsAsync(
        long guildId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> GetKnownUserIdsAsync(
        long userId,
        CancellationToken cancellationToken = default);
}
