using System.ComponentModel.DataAnnotations;

namespace Okidoki.App.Contracts;

public sealed class AuditLogQueryRequest : IValidatableObject
{
    public string? ActorId { get; init; }
    public string? Action { get; init; }
    public string? TargetKind { get; init; }
    public string? TargetId { get; init; }
    public AuditLogOutcome? Outcome { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public long? BeforeId { get; init; }

    [Range(1, 500)]
    public int Limit { get; init; } = 50;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BeforeId <= 0)
        {
            yield return new ValidationResult(
                "beforeId must be positive.",
                [nameof(BeforeId)]
            );
        }
        if (From is not null && To is not null && From >= To)
        {
            yield return new ValidationResult(
                "from must be earlier than to.",
                [nameof(From), nameof(To)]
            );
        }
    }

    public AuditLogQuery ToQuery() =>
        new()
        {
            ActorId = ActorId,
            Action = Action,
            TargetKind = TargetKind,
            TargetId = TargetId,
            Outcome = Outcome,
            FromUtc = From?.UtcDateTime,
            ToUtc = To?.UtcDateTime,
            BeforeId = BeforeId,
            Limit = Limit,
        };
}
