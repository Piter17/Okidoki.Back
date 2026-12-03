using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.App.Interfaces.Services;

namespace Okidoki.Infrastructure.Data;

public sealed class GuildMutationTransaction(AppDbContext context) : IGuildMutationTransaction, IAsyncDisposable, IDisposable
{
    private IDbContextTransaction? active;

    private void EnsureNoTransaction()
    {
        if (context.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("The guild mutation must own its transaction.");
    }

    private async Task BeginAsync(long guildId, CancellationToken ct)
    {
        active = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var resource = $"Okidoki.GuildMutation:{guildId}";
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource},
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51001, 'Could not acquire the guild mutation lock.', 1;
            """, ct);
    }

    public async Task<bool> PrepareAsync(long guildId, Func<CancellationToken, Task<bool>> prepare, CancellationToken cancellationToken)
    {
        var approved = false;
        EnsureNoTransaction();
        try
        {
            await BeginAsync(guildId, cancellationToken);
            approved = await prepare(cancellationToken);
            return approved;
        }
        finally
        {
            if (!approved)
                await DisposeAsync();
        }
    }

    public async Task<TResult> ExecuteAsync<TResult>(long guildId, Func<CancellationToken, Task<TResult>> mutation,
        CancellationToken cancellationToken)
    {
        EnsureNoTransaction();
        try
        {
            await BeginAsync(guildId, cancellationToken);
            var result = await mutation(cancellationToken);
            await CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            await DisposeAsync();
        }
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        var transaction = active ?? throw new InvalidOperationException("No guild mutation was prepared.");
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await DisposeAsync();
    }

    // The dispatch scope also disposes an uncommitted guard transaction on denial, validation failure or cancellation.
    public async ValueTask DisposeAsync()
    {
        if (active is not null)
            await active.DisposeAsync();
        active = null;
    }

    public void Dispose()
    {
        active?.Dispose();
        active = null;
    }
}
