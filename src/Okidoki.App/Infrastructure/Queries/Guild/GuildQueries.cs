namespace Okidoki.App.Infrastructure.Queries.Guild;

[RequiresPermission(GuildPermissions.None)]
public sealed record GetGuildQuery(long GuildId) : IGuildQuery<GuildDto?>;

public sealed record GetUserGuildsQuery : IQuery<List<GuildProfileDto>>;

[RequiresPermission(GuildPermissions.ReadContent)]
public sealed record GetGuildUsersQuery(long GuildId) : IGuildQuery<IReadOnlyList<UserProfileDto>>;

public sealed record GetGuildInvitationQuery(string InvitationCode) : IQuery<GuildInvitationDto?>;
