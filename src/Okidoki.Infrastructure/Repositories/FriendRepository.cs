using Microsoft.EntityFrameworkCore;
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

    public Task<bool> AreFriendsAsync(FriendPair pair, CancellationToken cancellationToken = default)
        => context.FriendRelations.AnyAsync(
            x => x.UserAId == pair.UserAId && x.UserBId == pair.UserBId, cancellationToken);

    public async Task<FriendPairState> LoadPairAsync(FriendPair pair, CancellationToken cancellationToken = default)
    {
        var relation = await context.FriendRelations.SingleOrDefaultAsync(
            x => x.UserAId == pair.UserAId && x.UserBId == pair.UserBId, cancellationToken);
        var requests = await context.FriendRequests
            .Where(x => (x.SenderId == pair.UserAId && x.TargetId == pair.UserBId)
                || (x.SenderId == pair.UserBId && x.TargetId == pair.UserAId))
            .Include(x => x.Sender)
            .Include(x => x.Target)
            .ToListAsync(cancellationToken);
        return new(pair, relation, requests);
    }

    public async Task AddRequestAsync(FriendRequest request, CancellationToken cancellationToken = default)
        => await context.FriendRequests.AddAsync(request, cancellationToken);

    public async Task AddRelationAsync(FriendRelation relation, CancellationToken cancellationToken = default)
        => await context.FriendRelations.AddAsync(relation, cancellationToken);
}
