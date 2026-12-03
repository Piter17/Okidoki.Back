using System.Net;
using Okidoki.Client.Client;
using Okidoki.Client.Model;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class UserGuildClient(ApiClientSession api, UserClient user)
{
    public async Task<GuildDto> Create(string name, CancellationToken cancellationToken = default)
    {
        var result = await api.Guilds.CreateGuildAsync(
            name,
            cancellationToken: cancellationToken
        );
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var guild = result.Ok();
        guild.Should().NotBeNull();
        guild.Name.Should().Be(name);
        guild.OwnerId.Should().Be(user.UserId);
        return guild;
    }

    public async Task<GuildInvitationDto> CreateInvitation(
        long guildId,
        int maxUses,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Guilds.CreateInvitationAsync(
            guildId,
            new CreateGuildInvitationRequest(maxUses: new Option<int?>(maxUses)),
            cancellationToken
        );
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var invitation = result.Ok();
        invitation.Should().NotBeNull();
        invitation.Guild.Id.Should().Be(guildId);
        invitation.Code.Should().NotBeNullOrEmpty();
        return invitation;
    }

    public async Task<GuildDto> Join(string code, CancellationToken cancellationToken = default)
    {
        var result = await api.Guilds.AcceptInvitationAsync(code, cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var guild = result.Ok();
        guild.Should().NotBeNull();
        return guild;
    }

    public async Task<GuildDto> Get(long id, CancellationToken cancellationToken = default)
    {
        var result = await api.Guilds.GetGuildByIdAsync(id, cancellationToken);
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var guild = result.Ok();
        guild.Should().NotBeNull();
        guild.Id.Should().Be(id);
        return guild;
    }

    public async Task<GuildRoleDto> CreateRole(
        long guildId,
        string name,
        GuildPermissions permissions,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Guilds.CreateRoleAsync(
            guildId,
            new CreateGuildRoleRequest(name: name, permissions: (long)permissions),
            cancellationToken
        );
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var role = result.Ok();
        role.Should().NotBeNull();
        role.GuildId.Should().Be(guildId);
        return role;
    }

    public async Task<GuildChannelDto> CreateChannel(
        long guildId,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Guilds.CreateChannelAsync(
            guildId,
            new CreateGuildChannelRequest(name, ChannelType.Text),
            cancellationToken
        );
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var channel = result.Ok();
        channel.Should().NotBeNull();
        return channel;
    }

    public async Task<HttpStatusCode> RemoveChannel(
        long guildId,
        long channelId,
        CancellationToken cancellationToken = default
    ) => (await api.Guilds.RemoveChannelAsync(guildId, channelId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> CreateInvitationStatus(
        long guildId,
        CancellationToken cancellationToken = default
    ) =>
        (await api.Guilds.CreateInvitationAsync(guildId, cancellationToken: cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> CreateRoleStatus(
        long guildId,
        GuildPermissions permissions,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Guilds.CreateRoleAsync(
                guildId,
                new CreateGuildRoleRequest(
                    name: "test-role",
                    permissions: (long)permissions
                ),
                cancellationToken
            )
        ).StatusCode;

    public async Task<HttpStatusCode> CreateRoleStatus(
        long guildId,
        string name,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Guilds.CreateRoleAsync(
                guildId,
                new CreateGuildRoleRequest(
                    name: name,
                    permissions: (long)GuildPermissions.None
                ),
                cancellationToken
            )
        ).StatusCode;

    public async Task<HttpStatusCode> AssignRoleStatus(
        long roleId,
        long userId,
        CancellationToken cancellationToken = default
    ) => (await api.Guilds.AssignRoleAsync(roleId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> UnassignRoleStatus(
        long roleId,
        long userId,
        CancellationToken cancellationToken = default
    ) => (await api.Guilds.UnassignRoleAsync(roleId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> RemoveRoleStatus(
        long roleId,
        CancellationToken cancellationToken = default
    ) => (await api.Guilds.RemoveRoleAsync(roleId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> MoveRoleStatus(
        long roleId,
        long? belowRoleId,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Guilds.MoveRoleAsync(
                roleId,
                new MoveGuildRoleRequest(belowRoleId),
                cancellationToken
            )
        ).StatusCode;

    public async Task<HttpStatusCode> KickUserStatus(
        long guildId,
        long userId,
        CancellationToken cancellationToken = default
    ) => (await api.Guilds.KickUserAsync(guildId, userId, cancellationToken)).StatusCode;

    public async Task<HttpStatusCode> UpdateGuildNameStatus(
        long guildId,
        string name,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Guilds.UpdateNameAsync(
                guildId,
                new UpdateGuildNameRequest(name),
                cancellationToken
            )
        ).StatusCode;
}
