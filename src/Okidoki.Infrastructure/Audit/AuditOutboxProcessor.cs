using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Audit;

public sealed class AuditOutboxProcessor(
    AppDbContext context,
    IAuditLogPublisher publisher,
    IAuditEnvironment environment,
    IOptions<AuditPublisherOptions> options,
    TimeProvider timeProvider
)
{
    public async Task<AuditOutboxBacklog> GetBacklogAsync(
        CancellationToken cancellationToken = default
    )
    {
        var sample = await context
            .AuditOutbox.Where(x =>
                x.Environment == environment.Environment
                && x.Region == environment.Region
                && x.QuarantinedAtUtc == null
            )
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Count = group.Count(),
                OldestCreatedAtUtc = group.Min(x => x.CreatedAtUtc),
            })
            .SingleOrDefaultAsync(cancellationToken);
        var quarantined = await context.AuditOutbox.CountAsync(
            x =>
                x.Environment == environment.Environment
                && x.Region == environment.Region
                && x.QuarantinedAtUtc != null,
            cancellationToken
        );
        if (sample is null)
            return new AuditOutboxBacklog(0, quarantined, TimeSpan.Zero);

        var age = timeProvider.GetUtcNow().UtcDateTime - sample.OldestCreatedAtUtc;
        return new AuditOutboxBacklog(
            sample.Count,
            quarantined,
            age < TimeSpan.Zero ? TimeSpan.Zero : age
        );
    }

    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken = default)
    {
        var claim = await ClaimAsync(cancellationToken);
        if (claim is null)
            return false;

        try
        {
            var events = claim
                .Messages.Select(message =>
                {
                    AuditEventEnvelope envelope;
                    try
                    {
                        envelope = JsonSerializer.Deserialize<AuditEventEnvelope>(message.Payload)
                            ?? throw new AuditOutboxPayloadException(
                                message.Id,
                                "Audit outbox message has an empty payload."
                            );
                    }
                    catch (JsonException exception)
                    {
                        throw new AuditOutboxPayloadException(
                            message.Id,
                            "Audit outbox message contains invalid JSON.",
                            exception
                        );
                    }
                    if (envelope.SchemaVersion != AuditEventEnvelope.CurrentSchemaVersion)
                        throw new AuditOutboxPayloadException(
                            message.Id,
                            $"Audit outbox message has unsupported schema version {envelope.SchemaVersion}."
                        );
                    if (
                        envelope.Environment != claim.Environment
                        || envelope.Region != claim.Region
                    )
                        throw new AuditOutboxPayloadException(
                            message.Id,
                            "Audit outbox message does not match its storage metadata."
                        );
                    return envelope;
                })
                .ToList();

            await publisher.PublishAsync(
                new AuditLogBatch
                {
                    BatchId = claim.BatchId,
                    Environment = claim.Environment,
                    Region = claim.Region,
                    FromUtc = claim.Messages.Min(x => x.OccurredAtUtc),
                    ToUtc = claim.Messages.Max(x => x.OccurredAtUtc),
                    Events = events,
                },
                cancellationToken
            );

            await AcknowledgeAsync(claim, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await ReleaseAsync(
                claim,
                exception,
                (exception as AuditOutboxPayloadException)?.MessageId,
                CancellationToken.None
            );
            throw;
        }
    }

    private async Task<ClaimedBatch?> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken
        );

        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 0;
            SELECT @result;
            """;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.Value = $"Okidoki.AuditOutbox.{environment.Environment}.{environment.Region}";
        command.Parameters.Add(resource);

        var lockResult = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        if (lockResult == -1)
            return null;
        if (lockResult < 0)
            throw new InvalidOperationException(
                $"Could not acquire the audit outbox lock: {lockResult}."
            );

        var availableBatch = await context
            .AuditOutbox.Where(x =>
                x.Environment == environment.Environment
                && x.Region == environment.Region
                && x.QuarantinedAtUtc == null
                && x.BatchId != null
                && x.AttemptCount < options.Value.MaxAttempts
                && (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= now)
            )
            .OrderBy(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id)
            .Select(x => x.BatchId)
            .FirstOrDefaultAsync(cancellationToken);

        List<AuditOutboxMessage> messages;
        Guid batchId;
        if (availableBatch is { } existingBatchId)
        {
            batchId = existingBatchId;
            messages = await context
                .AuditOutbox.Where(x =>
                    x.Environment == environment.Environment
                    && x.Region == environment.Region
                    && x.QuarantinedAtUtc == null
                    && x.BatchId == batchId
                    && x.AttemptCount < options.Value.MaxAttempts
                )
                .OrderBy(x => x.CreatedAtUtc)
                .ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }
        else
        {
            batchId = Guid.NewGuid();
            messages = await context
                .AuditOutbox.Where(x =>
                    x.Environment == environment.Environment
                    && x.Region == environment.Region
                    && x.QuarantinedAtUtc == null
                    && x.BatchId == null
                    && (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= now)
                )
                .OrderBy(x => x.CreatedAtUtc)
                .ThenBy(x => x.Id)
                .Take(options.Value.BatchSize)
                .ToListAsync(cancellationToken);
            foreach (var message in messages)
                message.BatchId = batchId;
        }

        if (messages.Count == 0)
            return null;

        var leaseToken = Guid.NewGuid();
        var leaseUntil = now.AddSeconds(options.Value.LeaseSeconds);
        foreach (var message in messages)
        {
            message.LeaseToken = leaseToken;
            message.LeaseUntilUtc = leaseUntil;
            message.AttemptCount++;
            message.LastAttemptAtUtc = now;
            message.LastError = null;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        context.ChangeTracker.Clear();

        return new ClaimedBatch(
            batchId,
            environment.Environment,
            environment.Region,
            leaseToken,
            messages.Select(x => new ClaimedMessage(x.Id, x.Payload, x.OccurredAtUtc)).ToList()
        );
    }

    private async Task AcknowledgeAsync(ClaimedBatch claim, CancellationToken cancellationToken)
    {
        var ids = claim.Messages.Select(x => x.Id).ToList();
        var deleted = await context
            .AuditOutbox.Where(x =>
                x.Environment == claim.Environment
                && x.Region == claim.Region
                && x.LeaseToken == claim.LeaseToken
                && ids.Contains(x.Id)
            )
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted != claim.Messages.Count)
            throw new InvalidOperationException(
                $"Audit batch {claim.BatchId} lost its lease before acknowledgement."
            );
    }

    private async Task ReleaseAsync(
        ClaimedBatch claim,
        Exception exception,
        long? permanentFailureMessageId,
        CancellationToken cancellationToken
    )
    {
        var error =
            exception.Message.Length <= 2048 ? exception.Message : exception.Message[..2048];
        var ids = claim.Messages.Select(x => x.Id).ToList();
        var quarantinedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        await context
            .AuditOutbox.Where(x =>
                x.Environment == claim.Environment
                && x.Region == claim.Region
                && x.LeaseToken == claim.LeaseToken
                && ids.Contains(x.Id)
            )
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(x => x.LeaseToken, (Guid?)null)
                        .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                        .SetProperty(x => x.LastError, error)
                        .SetProperty(
                            x => x.QuarantinedAtUtc,
                            x =>
                                x.Id == permanentFailureMessageId
                                || x.AttemptCount >= options.Value.MaxAttempts
                                    ? quarantinedAtUtc
                                    : null
                        ),
                cancellationToken
            );
    }

    private sealed record ClaimedBatch(
        Guid BatchId,
        string Environment,
        string Region,
        Guid LeaseToken,
        IReadOnlyList<ClaimedMessage> Messages
    );

    private sealed record ClaimedMessage(long Id, string Payload, DateTime OccurredAtUtc);
}

public sealed class AuditOutboxPayloadException(
    long messageId,
    string message,
    Exception? innerException = null
) : Exception($"Audit outbox message {messageId}: {message}", innerException)
{
    public long MessageId { get; } = messageId;
}

public sealed record AuditOutboxBacklog(int Pending, int Quarantined, TimeSpan OldestAge);
