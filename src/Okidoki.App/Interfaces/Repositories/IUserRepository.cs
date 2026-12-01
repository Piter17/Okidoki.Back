using Okidoki.Domain.Entities;

namespace Okidoki.App.Interfaces.Repositories;

public interface IUserRepository
{
    IQueryable<User> CurrentUser { get; }
    Task<string> GetFreeUserNameAsync(string profileName);
    Task<bool> IsUserNameUsedAsync(string profileName);
    Task<User?> GetUserAsync(long id, CancellationToken cancellationToken = default);
    Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task UpdateUserAsync(User user, CancellationToken cancellationToken = default);
}
