using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Okidoki.Redis;

public sealed class GuildAuthorizationMetrics : IDisposable
{
    public const string MeterName = "Okidoki.GuildAuthorization";

    private readonly Meter meter = new(MeterName);
    private readonly Counter<long> published;
    private readonly Counter<long> publicationErrors;
    private readonly Counter<long> samplingErrors;
    private readonly Counter<long> snapshotMissing;
    private readonly Counter<long> snapshotReadErrors;
    private OutboxSample? sample;
    private long lastWorkerAttempt;

    public GuildAuthorizationMetrics()
    {
        published = meter.CreateCounter<long>("guild_authorization.outbox.published");
        publicationErrors = meter.CreateCounter<long>("guild_authorization.outbox.errors");
        samplingErrors = meter.CreateCounter<long>("guild_authorization.outbox.sample_errors");
        snapshotMissing = meter.CreateCounter<long>("guild_authorization.snapshot.missing");
        snapshotReadErrors = meter.CreateCounter<long>("guild_authorization.snapshot.read_errors");
        meter.CreateObservableGauge<long>("guild_authorization.outbox.pending", ObservePending);
        meter.CreateObservableGauge<double>("guild_authorization.outbox.oldest_age", ObserveOldestAge, "s");
        meter.CreateObservableGauge<double>("guild_authorization.outbox.sample_age", ObserveSampleAge, "s");
        meter.CreateObservableGauge<double>("guild_authorization.outbox.worker_attempt_age", ObserveWorkerAge, "s");
    }

    public void RecordOutboxSample(long pending, double oldestAgeSeconds)
        => Volatile.Write(ref sample, new OutboxSample(pending, oldestAgeSeconds, Stopwatch.GetTimestamp()));

    public void RecordWorkerAttempt() => Interlocked.Exchange(ref lastWorkerAttempt, Stopwatch.GetTimestamp());
    public void RecordPublished() => published.Add(1);
    public void RecordPublicationError() => publicationErrors.Add(1);
    public void RecordSamplingError() => samplingErrors.Add(1);
    public void RecordSnapshotMissing() => snapshotMissing.Add(1);
    public void RecordSnapshotReadError() => snapshotReadErrors.Add(1);

    private IEnumerable<Measurement<long>> ObservePending()
    {
        var current = Volatile.Read(ref sample);
        return current is null ? [] : [new Measurement<long>(current.Pending)];
    }

    private IEnumerable<Measurement<double>> ObserveOldestAge()
    {
        var current = Volatile.Read(ref sample);
        if (current is null)
            return [];

        var age = current.Pending == 0
            ? 0
            : current.OldestAgeSeconds + Stopwatch.GetElapsedTime(current.Timestamp).TotalSeconds;
        return [new Measurement<double>(age)];
    }

    private IEnumerable<Measurement<double>> ObserveSampleAge()
    {
        var current = Volatile.Read(ref sample);
        return current is null ? [] : [new Measurement<double>(Stopwatch.GetElapsedTime(current.Timestamp).TotalSeconds)];
    }

    private IEnumerable<Measurement<double>> ObserveWorkerAge()
    {
        var timestamp = Interlocked.Read(ref lastWorkerAttempt);
        return timestamp == 0 ? [] : [new Measurement<double>(Stopwatch.GetElapsedTime(timestamp).TotalSeconds)];
    }

    public void Dispose() => meter.Dispose();

    private sealed record OutboxSample(long Pending, double OldestAgeSeconds, long Timestamp);
}
