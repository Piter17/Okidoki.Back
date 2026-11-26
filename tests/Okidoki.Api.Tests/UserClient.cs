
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
    public string AccessToken { get; private set; } = null!;
    private IUserApi UserApi { get; }
    private IGuildsApi GuildsApi { get; }
    private IAuthApi AuthApi { get; }
    private IChannelApi ChannelApi { get; }
    public IFriendsApi FriendsApi { get; }

    private UserClient(IServiceProvider services)
    {
        UserApi = services.GetRequiredService<IUserApi>();
        GuildsApi = services.GetRequiredService<IGuildsApi>();
        AuthApi = services.GetRequiredService<IAuthApi>();
        ChannelApi = services.GetRequiredService<IChannelApi>();
        FriendsApi = services.GetRequiredService<IFriendsApi>();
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
        user.AccessToken = tokenResponse.AccessToken;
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

    public async Task<GuildRoleDto> CreateRole(long guildId, string name, GuildPermissions permissions)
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

    public async Task<GuildChannelDto> CreateChannel(long guildId, string name, CancellationToken cancellationToken)
    {
        var result = await GuildsApi.CreateChannelAsync(
            guildId, new CreateGuildChannelRequest(name, ChannelType.Text), cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var channel = result.Ok();
        channel.Should().NotBeNull();
        return channel;
    }

    public async Task<HttpStatusCode> RemoveChannel(long guildId, long channelId, CancellationToken cancellationToken)
        => (await GuildsApi.RemoveChannelAsync(guildId, channelId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> GetMessagesStatus(long channelId, CancellationToken cancellationToken)
        => (await ChannelApi.GetMessagesAsync(channelId, cancellationToken: cancellationToken)).StatusCode;

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessages(long channelId, CancellationToken cancellationToken)
    {
        var result = await ChannelApi.GetMessagesAsync(channelId, cancellationToken: cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var messages = result.Ok();
        messages.Should().NotBeNull();
        return messages;
    }

    public async Task<(HttpStatusCode Status, ChatMessageDto? Message)> SendMessage(long channelId, string content, CancellationToken cancellationToken)
    {
        var result = await ChannelApi.SendMessageAsync(channelId, new PostMessageCommand(channelId, content), cancellationToken);
        return (result.StatusCode, result.StatusCode == HttpStatusCode.OK ? result.Ok() : null);
    }

    public async Task<HttpStatusCode> EditMessage(long channelId, long messageId, CancellationToken cancellationToken)
        => (await ChannelApi.EditMessageAsync(channelId, new EditMessageCommand(channelId, messageId, "edited"), cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> DeleteMessage(long channelId, long messageId, CancellationToken cancellationToken)
        => (await ChannelApi.DeleteMessageAsync(channelId, new DeleteMessageCommand(channelId, messageId), cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> CreateInvitationStatus(long guildId, CancellationToken cancellationToken)
        => (await GuildsApi.CreateInvitationAsync(guildId, cancellationToken: cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> CreateRoleStatus(long guildId, GuildPermissions permissions, CancellationToken cancellationToken)
        => (await GuildsApi.CreateRoleAsync(
            guildId, new CreateGuildRoleRequest(name: "test-role", permissions: permissions.ToString()), cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> CreateRoleStatus(long guildId, string name, CancellationToken cancellationToken)
        => (await GuildsApi.CreateRoleAsync(
            guildId, new CreateGuildRoleRequest(name: name, permissions: GuildPermissions.None.ToString()), cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> AssignRoleStatus(long roleId, long userId, CancellationToken cancellationToken)
        => (await GuildsApi.AssignRoleAsync(roleId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> UnassignRoleStatus(long roleId, long userId, CancellationToken cancellationToken)
        => (await GuildsApi.UnassignRoleAsync(roleId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> RemoveRoleStatus(long roleId, CancellationToken cancellationToken)
        => (await GuildsApi.RemoveRoleAsync(roleId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> MoveRoleStatus(long roleId, long? belowRoleId, CancellationToken cancellationToken)
        => (await GuildsApi.MoveRoleAsync(roleId, new MoveGuildRoleRequest(belowRoleId), cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> KickUserStatus(long guildId, long userId, CancellationToken cancellationToken)
        => (await GuildsApi.KickUserAsync(guildId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> UpdateGuildNameStatus(long guildId, string name, CancellationToken cancellationToken)
        => (await GuildsApi.UpdateNameAsync(guildId, new UpdateGuildNameRequest(name), cancellationToken)).StatusCode;
}