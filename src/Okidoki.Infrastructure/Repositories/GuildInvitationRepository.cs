using Microsoft.EntityFrameworkCore;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Repositories;

public sealed class GuildInvitationRepository(AppDbContext context) : IGuildInvitationRepository
{
    private IQueryable<GuildInvitation> Unexpired => context.GuildInvitations
        .Where(x => x.ValidUntil == null || x.ValidUntil > DateTime.UtcNow);

    public async Task AddInvitationAsync(GuildInvitation invitation, CancellationToken cancellationToken)
    {
        await context.GuildInvitations.AddAsync(invitation, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task<GuildInvitation?> GetInvitationAsync(string code, CancellationToken cancellationToken)
        => Unexpired.AsNoTracking()
            .Include(x => x.Guild.GuildProfile)
            .Include(x => x.CreatedBy)
            .FirstOrDefaultAsync(x => x.Code == code, cancellationToken);

    public Task<long?> FindGuildIdAsync(string code, CancellationToken cancellationToken)
        => Unexpired.Where(x => x.Code == code)
            .Select(x => (long?)x.GuildId).FirstOrDefaultAsync(cancellationToken);

    public Task<long?> FindValidInvitationIdAsync(long guildId, string code, CancellationToken cancellationToken)
        => Unexpired.Where(x => x.GuildId == guildId && x.Code == code)
            .Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> TryConsumeUseAsync(long invitationId, CancellationToken cancellationToken)
        => await Unexpired.Where(x => x.Id == invitationId && (x.MaxUses == null || x.Uses < x.MaxUses))
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Uses, x => x.Uses + 1), cancellationToken) == 1;
}
