namespace Okidoki.App.Interfaces.Services;

public interface IGuildMutationTransaction
{
    /// <summary>Keeps the lock for the handler only when the guard approves the prepared state.</summary>
    Task<bool> PrepareAsync(long guildId, Func<CancellationToken, Task<bool>> prepare, CancellationToken cancellationToken);
    Task CommitAsync(CancellationToken cancellationToken);
    /// <summary>Runs a mutation under the guild lock and returns only after its transaction commits.</summary>
    Task<TResult> ExecuteAsync<TResult>(long guildId, Func<CancellationToken, Task<TResult>> mutation,
        CancellationToken cancellationToken);
}
