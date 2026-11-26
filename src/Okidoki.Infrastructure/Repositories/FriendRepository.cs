using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Repositories;

public class FriendRepository(AppDbContext context) : IFriendRepository
{
    public Task<List<FriendRelation>> GetFriendsAsync(long userId, CancellationToken cancellationToken = default)
        => context.FriendRelations
            .Where(x => x.UserAId == userId || x.UserBId == userId)
            .Include(x => x.UserA)
            .Include(x => x.UserB)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public Task<List<FriendRequest>> GetReceivedRequestsAsync(long userId, CancellationToken cancellationToken = default)
        => context.FriendRequests
            .Where(x => x.TargetId == userId && x.State == InvitationState.Sent)
            .Include(x => x.Sender)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public Task<List<FriendRequest>> GetSentRequestsAsync(long userId, CancellationToken cancellationToken = default)
        => context.FriendRequests
            .Where(x => x.SenderId == userId && x.State == InvitationState.Sent)
            .Include(x => x.Target)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task<FriendRequestSendResult> SendRequestAsync(User sender, User target, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockPairAsync(sender.Id, target.Id, transaction, cancellationToken);

        var userA = Math.Min(sender.Id, target.Id);
        var userB = Math.Max(sender.Id, target.Id);
        if (await context.FriendRelations.AnyAsync(x => x.UserAId == userA && x.UserBId == userB, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return new(FriendRequestSendStatus.AlreadyFriends, null);
        }

        var outgoing = await context.FriendRequests.FirstOrDefaultAsync(
            x => x.SenderId == sender.Id && x.TargetId == target.Id, cancellationToken);
        var incoming = await context.FriendRequests.FirstOrDefaultAsync(
            x => x.SenderId == target.Id && x.TargetId == sender.Id && x.State == InvitationState.Sent, cancellationToken);

        if (outgoing?.State == InvitationState.Accepted)
            throw new InvalidOperationException("Accepted friend request has no corresponding friendship.");

        var status = incoming is not null ? FriendRequestSendStatus.Accepted
            : outgoing is null ? FriendRequestSendStatus.Created
            : outgoing.State == InvitationState.Sent ? FriendRequestSendStatus.AlreadyPending
            : FriendRequestSendStatus.Reopened;

        if (outgoing is null)
        {
            outgoing = new FriendRequest { Sender = sender, SenderId = sender.Id, Target = target, TargetId = target.Id };
            await context.FriendRequests.AddAsync(outgoing, cancellationToken);
        }

        if (status != FriendRequestSendStatus.AlreadyPending)
        {
            outgoing.State = incoming is null ? InvitationState.Sent : InvitationState.Accepted;
            outgoing.CreatedAt = DateTime.UtcNow;
            if (incoming is not null)
            {
                incoming.State = InvitationState.Accepted;
                await context.FriendRelations.AddAsync(
                    new FriendRelation { UserAId = userA, UserBId = userB, CreatedAt = DateTime.UtcNow }, cancellationToken);
            }
            await context.SaveChangesAsync(cancellationToken);
        }

        outgoing.Sender = sender;
        outgoing.Target = target;
        await transaction.CommitAsync(cancellationToken);
        return new(status, outgoing);
    }

    public async Task<bool> UpdateRequestStateAsync(
        long senderId, long targetId, InvitationState state, CancellationToken cancellationToken = default)
    {
        if (state is not (InvitationState.Accepted or InvitationState.Declined or InvitationState.Revoked))
            throw new ArgumentOutOfRangeException(nameof(state));

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockPairAsync(senderId, targetId, transaction, cancellationToken);
        var request = await context.FriendRequests.FirstOrDefaultAsync(
            x => x.SenderId == senderId && x.TargetId == targetId && x.State == InvitationState.Sent, cancellationToken);
        if (request is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        request.State = state;
        if (state == InvitationState.Accepted)
        {
            await context.FriendRelations.AddAsync(new FriendRelation
            {
                UserAId = Math.Min(senderId, targetId),
                UserBId = Math.Max(senderId, targetId),
                CreatedAt = DateTime.UtcNow,
            }, cancellationToken);
        }
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task LockPairAsync(long firstId, long secondId, IDbContextTransaction transaction, CancellationToken cancellationToken)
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
        parameter.Value = $"Okidoki.Friends:{Math.Min(firstId, secondId)}:{Math.Max(firstId, secondId)}";
        command.Parameters.Add(parameter);
        var result = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        if (result < 0)
            throw new InvalidOperationException($"Could not acquire the friendship lock: {result}.");
    }
}
