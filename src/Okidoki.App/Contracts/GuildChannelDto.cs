using Okidoki.Domain.Entities;

namespace Okidoki.App.Contracts;

public sealed class GuildChannelDto
{
    public required SnowflakeId Id { get; set; }
    public required SnowflakeId GuildId { get; set; }
    public SnowflakeId? ChannelGroupId { get; set; }
    public required string Name { get; set; } = string.Empty;
    public ChannelType Type { get; set; }
    public int OrderNumber { get; set; }
}
