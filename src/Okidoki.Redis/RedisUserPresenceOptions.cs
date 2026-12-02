namespace Okidoki.Redis;

public sealed class RedisUserPresenceOptions
{
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(5);
    public int SweepBatchSize { get; init; } = 100;

    internal void Validate()
    {
        if (LeaseDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(LeaseDuration));
        if (HeartbeatInterval <= TimeSpan.Zero || HeartbeatInterval >= LeaseDuration)
            throw new ArgumentOutOfRangeException(nameof(HeartbeatInterval));
        if (SweepInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(SweepInterval));
        if (SweepBatchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(SweepBatchSize));
    }
}
