namespace Okidoki.App.Contracts;

public sealed class GuildRoleDto
{
    public required SnowflakeId Id { get; set; }
    public required SnowflakeId GuildId { get; set; }
    public required string Name { get; set; } = string.Empty;
    public bool IsEveryone { get; set; }
    public int Priority { get; set; }
    public GuildPermissions Permissions { get; set; }
    public uint? Color { get; set; }
}
