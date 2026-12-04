namespace Okidoki.App.Interfaces.Services;

public sealed record AuditLogQuery
{
    public string? ActorId { get; init; }
    public string? Action { get; init; }
    public string? TargetKind { get; init; }
    public string? TargetId { get; init; }
    public AuditLogOutcome? Outcome { get; init; }
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }

    /// <summary>Returns entries older than this entry id (keyset paging, newest first).</summary>
    public long? BeforeId { get; init; }

    public int Limit { get; init; } = 50;
}

public interface IAuditLogReader
{
    Task<IReadOnlyList<AuditLogEntry>> QueryAsync(AuditLogQuery query, CancellationToken cancellationToken = default);
}
