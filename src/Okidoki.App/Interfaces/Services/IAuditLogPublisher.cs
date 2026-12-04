namespace Okidoki.App.Interfaces.Services;

public sealed record AuditEventEnvelope
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public required string Environment { get; init; }
    public required string Region { get; init; }
    public int InstanceId { get; init; }
    public required AuditLogEntry Entry { get; init; }
}

public sealed record AuditLogBatch
{
    public required Guid BatchId { get; init; }
    public required string Environment { get; init; }
    public required string Region { get; init; }
    public required DateTime FromUtc { get; init; }
    public required DateTime ToUtc { get; init; }
    public required IReadOnlyList<AuditEventEnvelope> Events { get; init; }
}

public interface IAuditLogPublisher
{
    Task PublishAsync(AuditLogBatch batch, CancellationToken cancellationToken = default);
}

public interface IAuditRetentionManager
{
    Task EnsureRetentionAsync(CancellationToken cancellationToken = default);
}
