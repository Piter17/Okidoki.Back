using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Okidoki.Kafka.Outbox;

public sealed class KafkaSqlOutboxProcessor(
    DbContext context,
    IRealTimeEnvelopeProducer producer,
    KafkaSqlOutboxProcessorOptions options,
    TimeProvider timeProvider
)
{
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken = default)
    {
        if (options.RetryDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "RetryDelay cannot be negative."
            );

        var now = timeProvider.GetUtcNow();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken
        );

        KafkaOutboxMessage? message = null;
        try
        {
            message = await context
                .Set<KafkaOutboxMessage>()
                .FromSqlInterpolated(
                    $"""
                    SELECT TOP (1) *
                    FROM [KafkaOutbox] WITH (UPDLOCK, READPAST, ROWLOCK)
                    WHERE [NextAttemptAtUtc] <= {now}
                    ORDER BY [NextAttemptAtUtc], [CreatedAtUtc], [Id]
                    """
                )
                .AsTracking()
                .SingleOrDefaultAsync(cancellationToken);

            if (message is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }

            var envelope = Deserialize(message);
            await producer.PublishAsync(envelope, cancellationToken);

            context.KafkaOutbox().Remove(message);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            if (message is not null)
                await RecordFailureAsync(message, now, exception, CancellationToken.None);
            throw;
        }
    }

    private RealTimeEnvelope<JsonElement> Deserialize(KafkaOutboxMessage message)
    {
        var envelope = RealTimeEnvelopeSerializer.Deserialize<JsonElement>(message.Payload);
        if (envelope.EventId != message.EventId)
            throw new InvalidRealTimeEnvelopeException(
                $"Stored outbox event id {message.EventId} does not match its envelope."
            );
        if (!string.Equals(envelope.EventType, message.EventType, StringComparison.Ordinal))
            throw new InvalidRealTimeEnvelopeException(
                $"Stored outbox event type for {message.EventId} does not match its envelope."
            );
        if (envelope.OccurredAtUtc != message.OccurredAtUtc)
            throw new InvalidRealTimeEnvelopeException(
                $"Stored outbox timestamp for {message.EventId} does not match its envelope."
            );
        return envelope;
    }

    private async Task RecordFailureAsync(
        KafkaOutboxMessage message,
        DateTimeOffset attemptedAt,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        context.ChangeTracker.Clear();
        var error = exception.Message;
        if (error.Length > 2048)
            error = error[..2048];
        var nextAttempt = attemptedAt.Add(options.RetryDelay);

        await context
            .KafkaOutbox()
            .Where(x => x.Id == message.Id && x.EventId == message.EventId)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                        .SetProperty(x => x.LastAttemptAtUtc, attemptedAt)
                        .SetProperty(x => x.NextAttemptAtUtc, nextAttempt)
                        .SetProperty(x => x.LastError, error),
                cancellationToken
            );
    }
}

internal static class KafkaOutboxDbContextExtensions
{
    public static DbSet<KafkaOutboxMessage> KafkaOutbox(this DbContext context) =>
        context.Set<KafkaOutboxMessage>();
}
