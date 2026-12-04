namespace Okidoki.App.Interfaces.Services;

public interface IFriendPairTransaction
{
    /// <summary>Locks the pair, runs the operation, saves changes and commits before returning.</summary>
    Task<TResult> ExecuteAsync<TResult>(
        FriendPair pair,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default);
}
