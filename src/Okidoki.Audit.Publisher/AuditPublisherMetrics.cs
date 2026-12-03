using System.Diagnostics.Metrics;
using Okidoki.Infrastructure.Audit;

namespace Okidoki.Audit.Publisher;

public sealed class AuditPublisherMetrics
{
    private long pending;
    private long quarantined;
    private long oldestAgeSeconds;

    private readonly Counter<long> attempts = Meter.CreateCounter<long>(
        "okidoki.audit.publisher.attempts",
        description: "Audit outbox publication attempts."
    );
    private readonly Counter<long> published = Meter.CreateCounter<long>(
        "okidoki.audit.publisher.published_batches",
        description: "Audit batches published successfully."
    );
    private readonly Counter<long> errors = Meter.CreateCounter<long>(
        "okidoki.audit.publisher.errors",
        description: "Audit batch publication errors."
    );

    public static readonly Meter Meter = new("Okidoki.Audit.Publisher");

    public AuditPublisherMetrics()
    {
        Meter.CreateObservableGauge(
            "okidoki.audit.outbox.pending",
            ObservePending,
            description: "Audit outbox entries waiting for publication."
        );
        Meter.CreateObservableGauge(
            "okidoki.audit.outbox.quarantined",
            ObserveQuarantined,
            description: "Audit outbox entries requiring operator intervention."
        );
        Meter.CreateObservableGauge(
            "okidoki.audit.outbox.oldest_age_seconds",
            ObserveOldestAge,
            description: "Age of the oldest audit outbox entry."
        );
    }

    public void RecordAttempt() => attempts.Add(1);

    public void RecordPublished() => published.Add(1);

    public void RecordError() => errors.Add(1);

    public void RecordBacklog(AuditOutboxBacklog backlog)
    {
        Volatile.Write(ref pending, backlog.Pending);
        Volatile.Write(ref quarantined, backlog.Quarantined);
        Volatile.Write(ref oldestAgeSeconds, (long)Math.Ceiling(backlog.OldestAge.TotalSeconds));
    }

    private long ObservePending() => Volatile.Read(ref pending);

    private long ObserveQuarantined() => Volatile.Read(ref quarantined);

    private long ObserveOldestAge() => Volatile.Read(ref oldestAgeSeconds);
}
