using System.Text.Json.Serialization;

namespace Okidoki.App.Contracts;

public sealed class MoveGuildRoleRequest
{
    [JsonRequired]
    public SnowflakeId? BelowRoleId { get; set; }
}
