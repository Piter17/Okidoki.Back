using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Okidoki.Client.Api;
using Okidoki.Client.Model;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class UserClient : IDisposable
{
    private readonly ApiClientSession api;

    private UserClient(ApiClientSession api, string accessToken)
    {
        this.api = api;
        AccessToken = accessToken;
        Auth = new UserAuthClient(api);
        Channels = new UserChannelClient(api);
        Friends = api.Friends;
        Guilds = new UserGuildClient(api, this);
        Profile = new UserProfileClient(api);
    }

    public long UserId { get; private set; }
    public string? Email { get; private set; }
    public string AccessToken { get; }
    public ApiClientSession Api => api;
    public UserAuthClient Auth { get; }
    public UserChannelClient Channels { get; }
    public IFriendsApi Friends { get; }
    public UserGuildClient Guilds { get; }
    public UserProfileClient Profile { get; }

    public static async Task<UserClient> CreateAsync(
        WebApplicationFactory<Program> factory,
        AccessTokenResponse tokenResponse
    )
    {
        var user = new UserClient(
            ApiClientSession.Create(factory, tokenResponse.AccessToken),
            tokenResponse.AccessToken
        );
        await user.GetUserInfo();
        return user;
    }

    public async Task<IdentityDto> GetUserInfo(CancellationToken cancellationToken = default)
    {
        var result = await api.Users.GetMeAsync(cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var userInfo = result.Ok();
        userInfo.Should().NotBeNull();
        UserId = userInfo.UserId;
        Email = userInfo.Email;
        return userInfo;
    }

    public void Dispose() => api.Dispose();
}

