using Okidoki.App.Interfaces.Services;

namespace Okidoki.App.Services;

public class UserContext : IUserContext
{
    public long UserId { get; set; }
}