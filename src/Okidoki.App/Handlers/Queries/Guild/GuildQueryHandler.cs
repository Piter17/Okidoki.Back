using Okidoki.App.Infrastructure.Queries.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;

namespace Okidoki.App.Handlers.Queries.Guild;

public sealed class GuildQueryHandler(
    IGuildRepository guildRepository,
    IUserContext userContext,
    IUserPresence userPresence,
    IGuildInvitationService guildService)
    : IQueryHandler<GetGuildQuery, GuildDto?>,
      IQueryHandler<GetUserGuildsQuery, List<GuildProfileDto>>,
      IQueryHandler<GetGuildUsersQuery, IReadOnlyList<UserProfileDto>>,
      IQueryHandler<GetGuildInvitationQuery, GuildInvitationDto?>
{
    public async Task<GuildDto?> HandleAsync(GetGuildQuery query, CancellationToken cancellationToken = default)
    {
        var guild = await guildRepository.GetByIdAsync(query.GuildId, cancellationToken);
        return guild is null ? null : GuildMapper.ToDto(guild);
    }

    public async Task<List<GuildProfileDto>> HandleAsync(GetUserGuildsQuery query, CancellationToken cancellationToken = default)
    {
        var guilds = await guildRepository.GetForUserAsync(userContext.UserId, cancellationToken);
        return guilds.ConvertAll(GuildMapper.ToDto);
    }

    public async Task<IReadOnlyList<UserProfileDto>> HandleAsync(GetGuildUsersQuery query, CancellationToken cancellationToken = default)
    {
        var users = await guildRepository.GetUserListAsync(query.GuildId, cancellationToken);
        var onlineStates = await userPresence.GetOnlineStatesAsync(
            users.Select(user => user.Id),
            cancellationToken);
        return users.Select(user => UserProfileMapper.ToDto(user,
            onlineStates[user.Id] ? UserOnlineState.Online : UserOnlineState.Offline)).ToList();
    }

    public async Task<GuildInvitationDto?> HandleAsync(GetGuildInvitationQuery query, CancellationToken cancellationToken = default)
    {
        var invitation = await guildService.GetInvitationAsync(query.InvitationCode, cancellationToken);
        return invitation is null ? null : GuildMapper.ToDto(invitation);
    }
}
