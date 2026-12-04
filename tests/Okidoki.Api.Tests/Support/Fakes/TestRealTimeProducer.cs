using System.Collections.Concurrent;
using System.Text.Json;
using Okidoki.Api.Hubs;
using Okidoki.App.Contracts;
using Okidoki.Kafka;

namespace Okidoki.Api.Tests.Support.Fakes;

internal class RecordingRealTimeEnvelopeProducer : IRealTimeEnvelopeProducer
{
    private readonly ConcurrentQueue<RealTimeEnvelope<RealTimeDispatchEvent>> events = new();

    public IReadOnlyList<RealTimeEnvelope<RealTimeDispatchEvent>> Events => events.ToArray();
    public RealTimeEnvelope<RealTimeDispatchEvent> Last => events.Last();
    public int EventCount => events.Count;

    public virtual async Task<Guid> PublishAsync<TPayload>(
        RealTimeEnvelope<TPayload> envelope,
        CancellationToken cancellationToken = default)
    {
        RealTimeEnvelope<RealTimeDispatchEvent> dispatch;
        if (envelope is RealTimeEnvelope<RealTimeDispatchEvent> typed)
        {
            dispatch = typed;
        }
        else if (envelope.Payload is JsonElement json)
        {
            var payload = json.Deserialize<RealTimeDispatchEvent>(
                RealTimeEnvelopeSerializer.JsonOptions)
                ?? throw new InvalidOperationException("The real-time dispatch payload is null.");
            dispatch = new(
                envelope.EventId,
                envelope.EventType,
                envelope.OccurredAtUtc,
                envelope.SchemaVersion,
                payload);
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported real-time payload {typeof(TPayload).Name}.");
        }
        events.Enqueue(dispatch);
        await OnPublishedAsync(dispatch, cancellationToken);
        return envelope.EventId;
    }

    protected virtual Task OnPublishedAsync(
        RealTimeEnvelope<RealTimeDispatchEvent> envelope,
        CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

internal sealed class InProcessRealTimeEnvelopeProducer(
    SignalRRealTimeDispatcher dispatcher) : RecordingRealTimeEnvelopeProducer
{
    protected override Task OnPublishedAsync(
        RealTimeEnvelope<RealTimeDispatchEvent> envelope,
        CancellationToken cancellationToken) =>
        dispatcher.HandleAsync(
            envelope,
            new RealTimeMessageMetadata("test", 0, Events.Count, envelope.EventId.ToString(), null),
            cancellationToken);
}
