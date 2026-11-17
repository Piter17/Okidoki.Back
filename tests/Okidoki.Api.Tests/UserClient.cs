using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Client.Api;
using Okidoki.Client.Client;
using Okidoki.Client.Extensions;
using Okidoki.Client.Model;
using Okidoki.Domain.Authorization;
using System.Net;

namespace Okidoki.Api.Tests;

public sealed class UserClient
{
    public long UserId { get; private set; }
    public string? Email { get; private set; }
    private IUserApi UserApi { get; }
    private IGuildsApi GuildsApi { get; }
    private IAuthApi AuthApi { get; }
    private IChannelApi ChannelApi { get; }

    private UserClient(IServiceProvider services)
    {
        UserApi = services.GetRequiredService<IUserApi>();
        GuildsApi = services.GetRequiredService<IGuildsApi>();
        AuthApi = services.GetRequiredService<IAuthApi>();
        ChannelApi = services.GetRequiredService<IChannelApi>();
    }

    public static async Task<UserClient> CreateAsync(
        ApiWebApplicationFactory factory,
        AccessTokenResponse tokenResponse)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(options =>
        {
            options.AddTokens(new BearerToken(tokenResponse.AccessToken));
            options.UseProvider<RateLimitProvider<BearerToken>, BearerToken>();
            options.AddApiHttpClients(
            client =>
            {
                client.BaseAddress = factory.Server.BaseAddress;
            },
                builder => builder.ConfigurePrimaryHttpMessageHandler(() => factory.Server.CreateHandler()));
        });

        var user = new UserClient(services.BuildServiceProvider());
        await user.GetUserInfo();

        return user;
    }

    public async Task AddCredentials(string email, string password)
    {
        var result = await AuthApi.AddCredentialsAsync(new AddCredentialsRequest(email, password));

        result.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    public async Task<IdentityDto> GetUserInfo()
    {
        var result = await UserApi.GetMeAsync();
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var userInfo = result.Ok();
        userInfo.Should().NotBeNull();

        UserId = userInfo.UserId;
        Email = userInfo.Email;

        return userInfo;
    }

    public async Task<GuildDto> CreateGuild(string name)
    {
        var result = await GuildsApi.CreateGuildAsync(name);
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var guild = result.Ok();

        guild.Should().NotBeNull();
        guild.Name.Should().Be(name);
        guild.OwnerId.Should().Be(UserId);

        return guild;
    }

    public async Task<GuildInvitationDto> CreateGuildInvitation(long guildId, int maxUses)
    {
        var result = await GuildsApi.CreateInvitationAsync(
            guildId,
            new CreateGuildInvitationRequest(maxUses: new Option<int?>(maxUses)));
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var invitation = result.Ok();

        invitation.Should().NotBeNull();
        invitation.Guild.Id.Should().Be(guildId);
        invitation.Code.Should().NotBeNullOrEmpty();

        return invitation;
    }

    public async Task<GuildDto> JoinGuild(string code)
    {
        var result = await GuildsApi.AcceptInvitationAsync(code);
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var guild = result.Ok();
        guild.Should().NotBeNull();

        return guild;
    }

    public async Task<GuildDto> GetGuild(long id)
    {
        var result = await GuildsApi.GetGuildByIdAsync(id);
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var guild = result.Ok();
        guild.Should().NotBeNull();
        guild.Id.Should().Be(id);

        return guild;
    }

    public async Task<GuildRoleDto> CreateRole(long guildId, string name, Permissions permissions)
    {
        var result = await GuildsApi.CreateRoleAsync(guildId, new CreateGuildRoleRequest(
            name: name,
            permissions: permissions.ToString()
        ));
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var role = result.Ok();
        role.Should().NotBeNull();
        role.GuildId.Should().Be(guildId);

        return role;
    }

    public async Task<HttpStatusCode> GetMessagesStatus(long channelId, CancellationToken cancellationToken)
        => (await ChannelApi.GetMessagesAsync(channelId, cancellationToken: cancellationToken)).StatusCode;
}