using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Infrastructure.Data;

public sealed class FriendPairTransaction(AppDbContext context) : IFriendPairTransaction
{
    public async Task<TResult> ExecuteAsync<TResult>(
        FriendPair pair,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        if (pair.UserAId >= pair.UserBId)
            throw new ArgumentException("The friend pair must contain two ordered, distinct users.", nameof(pair));

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockPairAsync(pair, transaction, cancellationToken);
        var result = await operation(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task LockPairAsync(FriendPair pair, IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        // Serialize both directions of a pair across application instances.
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = @resource,
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            SELECT @result;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.DbType = DbType.String;
        parameter.Value = $"Okidoki.Friends:{pair.UserAId}:{pair.UserBId}";
        command.Parameters.Add(parameter);
        var result = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        if (result < 0)
            throw new InvalidOperationException($"Could not acquire the friendship lock: {result}.");
    }
}
