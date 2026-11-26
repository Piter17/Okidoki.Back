namespace Okidoki.App.Contracts;

public sealed class ChatMessageDto
{
    public required SnowflakeId Id { get; set; }
    public required SnowflakeId GuildChannelId { get; set; }
    public required SnowflakeId SenderId { get; set; }
    public required string Content { get; set; } = string.Empty;
    public required DateTime SendTime { get; set; }
    public DateTime? ModifiedTime { get; set; }
}
