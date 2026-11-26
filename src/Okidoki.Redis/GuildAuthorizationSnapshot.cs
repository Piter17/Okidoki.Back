using Okidoki.Domain.Authorization;
using System.Text.Json.Serialization;

namespace Okidoki.Redis;

public sealed record GuildAuthorizationSnapshot(
    [property: JsonRequired] long GuildId,
    [property: JsonRequired] long OwnerId,
    [property: JsonRequired] long[] MemberIds,
    [property: JsonRequired] GuildPermissions EveryonePermissions,
    [property: JsonRequired] GuildAuthorizationRole[] Roles);

public sealed record GuildAuthorizationRole(
    [property: JsonRequired] long RoleId,
    [property: JsonRequired] GuildPermissions Permissions,
    [property: JsonRequired] long[] MemberIds);
