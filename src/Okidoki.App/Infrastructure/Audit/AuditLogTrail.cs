using System.Diagnostics;
using IdGen;
using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Audit;

/// <summary>Adapts LiteBus audit records to the application's audit log store.</summary>
public sealed class AuditLogTrail(IAuditLogWriter writer, IIdGenerator<long> idGenerator) : IAuditTrail
{
    public Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default) =>
        writer.AppendAsync(
            new AuditLogEntry
            {
                Id = idGenerator.CreateId(),
                Action = record.Action,
                Category = record.Category,
                Outcome = MapOutcome(record.Outcome),
                ActorKind = record.Actor?.Kind,
                ActorId = record.Actor?.Id,
                OnBehalfOfId = record.Actor?.OnBehalfOf,
                TargetKind = record.TargetKind,
                TargetId = record.TargetId,
                Reason = record.Reason,
                FailureCode = record.FailureCode,
                MessageType = record.MessageType ?? string.Empty,
                CorrelationId = record.CorrelationId ?? Activity.Current?.TraceId.ToString(),
                OccurredAtUtc = record.OccurredAt.UtcDateTime,
                Duration = record.Duration,
                Properties = record.Properties?.ToDictionary() ?? [],
            },
            cancellationToken
        );

    private static AuditLogOutcome MapOutcome(AuditOutcome outcome) =>
        outcome switch
        {
            AuditOutcome.Succeeded => AuditLogOutcome.Succeeded,
            AuditOutcome.Denied => AuditLogOutcome.Denied,
            AuditOutcome.Failed => AuditLogOutcome.Failed,
            AuditOutcome.Canceled => AuditLogOutcome.Canceled,
            AuditOutcome.Invalid => AuditLogOutcome.Invalid,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
        };
}
