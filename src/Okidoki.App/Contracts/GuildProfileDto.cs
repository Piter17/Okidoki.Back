using Okidoki.App.Attributes;

namespace Okidoki.App.Contracts;

public class GuildProfileDto
{
    public required SnowflakeId Id { get; set; }
    public required string Name { get; set; } = null!;
    public SnowflakeId? MainChannelId {get; set; }

    [CdnResource]
    public string? Image { get; set; }
}
