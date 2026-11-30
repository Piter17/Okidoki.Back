using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Infrastructure.Queries.Guild;

namespace Okidoki.Api.Controllers;

public class GuildsController(ICommandMediator commandMediator, IQueryMediator queryMediator)
    : BaseController
{
    [HttpGet("{guildId:SnowflakeId}")]
    public async Task<Results<Ok<GuildDto>, NotFound>> GetGuildById(
        [FromRoute] SnowflakeId guildId,
        CancellationToken cancellationToken
    )
    {
        var guild = await queryMediator.QueryAsync(new GetGuildQuery(guildId), cancellationToken);
        return guild is null ? TypedResults.NotFound() : TypedResults.Ok(guild);
    }

    [HttpGet("user")]
    public async Task<Results<Ok<List<GuildProfileDto>>, BadRequest>> GetGuildsForUser(
        CancellationToken cancellationToken
    )
    {
        return TypedResults.Ok(
            await queryMediator.QueryAsync(new GetUserGuildsQuery(), cancellationToken)
        );
    }

    [HttpGet("{guildId:SnowflakeId}/userList")]
    public async Task<Results<Ok<List<UserProfileDto>>, BadRequest>> GetUserList(
        SnowflakeId guildId,
        CancellationToken cancellationToken
    )
    {
        var users = await queryMediator.QueryAsync(
            new GetGuildUsersQuery(guildId),
            cancellationToken
        );
        return TypedResults.Ok(users.ToList());
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<Results<Ok<GuildDto>, BadRequest<string>>> CreateGuild(
        [FromForm] CreateGuildRequest request,
        IFormFile? image,
        CancellationToken cancellationToken
    )
    {
        await using var content = image?.OpenReadStream();
        var guild = await commandMediator.SendAsync(
            new CreateGuildCommand(
                request.Name,
                content,
                image?.FileName,
                image?.ContentType,
                image?.Length
            ),
            cancellationToken
        );
        return TypedResults.Ok(guild);
    }

    [HttpPost("{guildId:SnowflakeId}/invites")]
    public async Task<Results<Ok<GuildInvitationDto>, NotFound>> CreateInvitation(
        [FromRoute] SnowflakeId guildId,
        [FromBody] CreateGuildInvitationRequest? request,
        CancellationToken cancellationToken
    )
    {
        var invitation = await commandMediator.SendAsync(
            new CreateGuildInvitationCommand(guildId, request?.ValidUntil, request?.MaxUses),
            cancellationToken
        );
        return TypedResults.Ok(invitation);
    }

    [AllowAnonymous]
    [HttpGet("invites/{invitationCode}")]
    public async Task<Results<Ok<GuildInvitationDto>, NotFound>> GetInvitation(
        [FromRoute] string invitationCode,
        CancellationToken cancellationToken
    )
    {
        var invitation = await queryMediator.QueryAsync(
            new GetGuildInvitationQuery(invitationCode),
            cancellationToken
        );
        return invitation is null ? TypedResults.NotFound() : TypedResults.Ok(invitation);
    }

    [HttpPost("invites/{invitationCode}/accept")]
    public async Task<Results<Ok<GuildDto>, NotFound>> AcceptInvitation(
        [FromRoute] string invitationCode,
        CancellationToken cancellationToken
    )
    {
        var guild = await commandMediator.SendAsync(
            new AcceptGuildInvitationCommand(invitationCode),
            cancellationToken
        );
        return guild is null ? TypedResults.NotFound() : TypedResults.Ok(guild);
    }

    [HttpDelete("{guildId:SnowflakeId}/membership")]
    public async Task<Results<NoContent, NotFound>> LeaveGuild(
        [FromRoute] SnowflakeId guildId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(new LeaveGuildCommand(guildId), cancellationToken)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpDelete("{guildId:SnowflakeId}/users/{userId:SnowflakeId}")]
    public async Task<Results<NoContent, NotFound>> KickUser(
        [FromRoute] SnowflakeId guildId,
        [FromRoute] SnowflakeId userId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new KickGuildUserCommand(guildId, userId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpPost("{guildId:SnowflakeId}/channels")]
    public async Task<Results<Ok<GuildChannelDto>, NotFound>> CreateChannel(
        [FromRoute] SnowflakeId guildId,
        [FromBody] CreateGuildChannelRequest request,
        CancellationToken cancellationToken
    )
    {
        var channel = await commandMediator.SendAsync(
            new CreateGuildChannelCommand(guildId, request.GroupId, request.Name, request.Type),
            cancellationToken
        );
        return TypedResults.Ok(channel);
    }

    [HttpDelete("{guildId:SnowflakeId}/channels/{channelId:SnowflakeId}")]
    public async Task<Results<NoContent, NotFound>> RemoveChannel(
        [FromRoute] SnowflakeId guildId,
        [FromRoute] SnowflakeId channelId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new RemoveGuildChannelCommand(guildId, channelId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpPost("{guildId:SnowflakeId}/roles")]
    public async Task<Results<Ok<GuildRoleDto>, NotFound, BadRequest<string>>> CreateRole(
        [FromRoute] SnowflakeId guildId,
        [FromBody] CreateGuildRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        var role = await commandMediator.SendAsync(
            new CreateGuildRoleCommand(guildId, request.Name, request.Permissions),
            cancellationToken
        );
        return TypedResults.Ok(role);
    }

    [HttpDelete("roles/{roleId:SnowflakeId}")]
    public async Task<Results<NoContent, NotFound>> RemoveRole(
        [FromRoute] SnowflakeId roleId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new RemoveGuildRoleCommand(roleId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpPut("roles/{roleId:SnowflakeId}/position")]
    public async Task<Results<NoContent, NotFound>> MoveRole(
        [FromRoute] SnowflakeId roleId,
        [FromBody] MoveGuildRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new MoveGuildRoleCommand(roleId, request.BelowRoleId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpPut("roles/{roleId:SnowflakeId}/users/{userId:SnowflakeId}")]
    public async Task<Results<NoContent, NotFound>> AssignRole(
        [FromRoute] SnowflakeId roleId,
        [FromRoute] SnowflakeId userId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new AssignGuildRoleCommand(roleId, userId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpDelete("roles/{roleId:SnowflakeId}/users/{userId:SnowflakeId}")]
    public async Task<Results<NoContent, NotFound>> UnassignRole(
        [FromRoute] SnowflakeId roleId,
        [FromRoute] SnowflakeId userId,
        CancellationToken cancellationToken
    )
    {
        return await commandMediator.SendAsync(
            new UnassignGuildRoleCommand(roleId, userId),
            cancellationToken
        )
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    [HttpPatch("{guildId:SnowflakeId}/name")]
    public async Task<Results<Ok<GuildProfileDto>, NotFound>> UpdateName(
        [FromRoute] SnowflakeId guildId,
        [FromBody] UpdateGuildNameRequest request,
        CancellationToken cancellationToken
    )
    {
        var profile = await commandMediator.SendAsync(
            new UpdateGuildNameCommand(guildId, request.Name),
            cancellationToken
        );
        return profile is null ? TypedResults.NotFound() : TypedResults.Ok(profile);
    }

    [HttpPatch("{guildId:SnowflakeId}/image")]
    [Consumes("multipart/form-data")]
    public async Task<Results<Ok<GuildProfileDto>, NotFound, BadRequest<string>>> UpdateImage(
        [FromRoute] SnowflakeId guildId,
        IFormFile image,
        CancellationToken cancellationToken
    )
    {
        await using var content = image.OpenReadStream();
        var profile = await commandMediator.SendAsync(
            new UpdateGuildImageCommand(
                guildId,
                content,
                image.FileName,
                image.ContentType,
                image.Length
            ),
            cancellationToken
        );
        return profile is null ? TypedResults.NotFound() : TypedResults.Ok(profile);
    }
}

