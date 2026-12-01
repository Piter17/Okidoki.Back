namespace Okidoki.Infrastructure.Data;

public sealed class AuditOutboxMessage
{
    public long Id { get; set; }
    public required string Environment { get; set; }
    public required string Region { get; set; }
    public required string Payload { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid? BatchId { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime? QuarantinedAtUtc { get; set; }
}
