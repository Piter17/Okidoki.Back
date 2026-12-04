namespace Okidoki.App.Contracts;


public sealed class SentRequestDto
{
    public required SnowflakeId TargetId { get; set; }
    public required UserProfileDto Target { get; set; } = null!;
    public required DateTime CreatedAt { get; set; }
}
