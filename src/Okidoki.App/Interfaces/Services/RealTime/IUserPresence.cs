namespace Okidoki.App.Interfaces.Services.RealTime;

public interface IUserPresence
{
    Task<bool> AddConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default);

    Task<bool> RemoveConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default);

    Task<bool> IsOnlineAsync(
        long userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<long, bool>> GetOnlineStatesAsync(
        IEnumerable<long> userIds,
        CancellationToken cancellationToken = default);
}
