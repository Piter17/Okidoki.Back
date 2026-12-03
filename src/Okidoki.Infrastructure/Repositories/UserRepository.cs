using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Repositories;

public class UserRepository(AppDbContext context, ClaimsPrincipal claims, Random random) : IUserRepository
{
    public IQueryable<User> CurrentUser =>
        context.Accounts.Where(x => x.Id == GetCurrentUserId());

    public async Task<string> GetFreeUserNameAsync(string profileName)
    {
        var cmpString = profileName + "#";
        var totalLen = profileName.Length + 4;
        var used = await context.Accounts
            .Where(x => x.Username.StartsWith(profileName)
                && x.Username.Length == totalLen)
            .Select(x => x.Username)
            .AsNoTracking()
            .ToListAsync()!;

        string generated;
        int i = 0;

        do
        {
            generated = $"{profileName}#" + random.Next(9999).ToString().PadLeft(4, '0');
            i++;
            if (i > 100)
                return $"{profileName}#" + random.Next(99999999).ToString().PadLeft(8, '0');
        }
        while (used.Contains(generated));

        return generated;
    }

    public Task<bool> IsUserNameUsedAsync(string userName)
        => context.Accounts.AnyAsync(x => x.Username == userName);

    public Task<User?> GetUserAsync(long id, CancellationToken cancellationToken = default)
        => context.Accounts
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default)
        => context.Accounts.FirstOrDefaultAsync(x => x.Username == username, cancellationToken);


    public async Task UpdateUserAsync(User user, CancellationToken cancellationToken = default)
    {
        context.Accounts.Update(user);
        await context.SaveChangesAsync(cancellationToken);
    }

    private long GetCurrentUserId()
    {
        var value = claims.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? claims.FindFirst("sub")?.Value
            ?? "0";

        return long.TryParse(value, out var userId) ? userId : 0;
    }
}
