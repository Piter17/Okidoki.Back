namespace Okidoki.Domain.Entities;

public enum AuditLogOutcome
{
    Succeeded,
    Denied,
    Failed,
    Canceled,
    Invalid,
}

public class AuditLogEntry
{
    public long Id { get; set; }
    public required string Action { get; set; }
    public string? Category { get; set; }
    public AuditLogOutcome Outcome { get; set; }
    public string? ActorKind { get; set; }
    public string? ActorId { get; set; }
    public string? OnBehalfOfId { get; set; }
    public string? TargetKind { get; set; }
    public string? TargetId { get; set; }
    public string? Reason { get; set; }
    public string? FailureCode { get; set; }
    public required string MessageType { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public TimeSpan Duration { get; set; }
    public Dictionary<string, string> Properties { get; set; } = [];
}
