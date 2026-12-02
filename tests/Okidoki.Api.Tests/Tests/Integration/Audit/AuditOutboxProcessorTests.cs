using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Audit;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests.Tests.Integration.Audit;

[Collection(SqlIntegrationCollection.Name)]
public sealed class AuditOutboxProcessorTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task FailedPublicationRetriesTheSameRegionalBatch()
    {
        var token = TestContext.Current.CancellationToken;
        const string region = "audit-retry-region";
        await SeedAsync(
            [
                CreateMessage(90_001, region),
                CreateMessage(90_002, region),
                CreateMessage(90_003, region),
                CreateMessage(90_004, "other-region"),
            ],
            token
        );
        var publisher = new RecordingPublisher(failures: 1);
        await using var scope = Factory.Services.CreateAsyncScope();
        var processor = CreateProcessor(scope, publisher, region);

        await processor
            .Invoking(x => x.ProcessOneAsync(token))
            .Should()
            .ThrowAsync<InvalidOperationException>();

        Guid? failedBatchId;
        await using (var verification = Factory.Services.CreateAsyncScope())
        {
            var retained = await verification
                .ServiceProvider.GetRequiredService<AppDbContext>()
                .AuditOutbox.Where(x => x.Region == region)
                .OrderBy(x => x.Id)
                .ToListAsync(token);
            retained.Should().HaveCount(3);
            retained.Select(x => x.BatchId).Distinct().Should().ContainSingle();
            failedBatchId = retained[0].BatchId;
            retained
                .Should()
                .OnlyContain(x =>
                    x.LeaseToken == null
                    && x.LeaseUntilUtc == null
                    && x.AttemptCount == 1
                    && x.LastError == "simulated publication failure"
                );
        }

        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        publisher.Batches.Should().ContainSingle();
        var publishedBatch = publisher.Batches.Single();
        failedBatchId.Should().NotBeNull();
        publishedBatch.BatchId.Should().Be(failedBatchId!.Value);
        publishedBatch.Events.Select(x => x.Entry.Id).Should().Equal(90_001, 90_002, 90_003);

        await using (var verification = Factory.Services.CreateAsyncScope())
        {
            var remaining = await verification
                .ServiceProvider.GetRequiredService<AppDbContext>()
                .AuditOutbox.AsNoTracking()
                .Where(x => x.Region == region || x.Region == "other-region")
                .Select(x => new { x.Id, x.Region })
                .ToListAsync(token);
            var remainingEntry = remaining.Should().ContainSingle().Subject;
            remainingEntry.Id.Should().Be(90_004);
            remainingEntry.Region.Should().Be("other-region");
        }
    }

    [Fact]
    public async Task MultipleWorkersDoNotPublishTheSameBatch()
    {
        var token = TestContext.Current.CancellationToken;
        const string region = "audit-concurrent-region";
        await SeedAsync([CreateMessage(91_001, region), CreateMessage(91_002, region)], token);
        var publisher = new RecordingPublisher();
        await using var firstScope = Factory.Services.CreateAsyncScope();
        await using var secondScope = Factory.Services.CreateAsyncScope();
        var first = CreateProcessor(firstScope, publisher, region);
        var second = CreateProcessor(secondScope, publisher, region);

        var results = await Task.WhenAll(
            first.ProcessOneAsync(token),
            second.ProcessOneAsync(token)
        );

        results.Should().ContainSingle(x => x);
        publisher.Batches.Should().ContainSingle();
        publisher.Batches.Single().Events.Should().HaveCount(2);
        await using var verification = Factory.Services.CreateAsyncScope();
        (
            await verification
                .ServiceProvider.GetRequiredService<AppDbContext>()
                .AuditOutbox.AnyAsync(x => x.Region == region, token)
        )
            .Should()
            .BeFalse();
    }

    [Fact]
    public async Task InvalidPayloadIsQuarantinedWithoutBlockingTheRestOfTheBatch()
    {
        var token = TestContext.Current.CancellationToken;
        const string region = "audit-quarantine-region";
        var invalid = CreateMessage(92_001, region);
        invalid.Payload = "{\"schemaVersion\":";
        await SeedAsync([invalid, CreateMessage(92_002, region)], token);
        var publisher = new RecordingPublisher();
        await using var scope = Factory.Services.CreateAsyncScope();
        var processor = CreateProcessor(scope, publisher, region);

        await processor
            .Invoking(x => x.ProcessOneAsync(token))
            .Should()
            .ThrowAsync<AuditOutboxPayloadException>();

        await using (var verification = Factory.Services.CreateAsyncScope())
        {
            var retained = await verification
                .ServiceProvider.GetRequiredService<AppDbContext>()
                .AuditOutbox.AsNoTracking()
                .Where(x => x.Region == region)
                .OrderBy(x => x.Id)
                .ToListAsync(token);
            retained.Should().HaveCount(2);
            retained[0].Id.Should().Be(92_001);
            retained[0].QuarantinedAtUtc.Should().NotBeNull();
            retained[1].Id.Should().Be(92_002);
            retained[1].QuarantinedAtUtc.Should().BeNull();
            retained[1].BatchId.Should().Be(retained[0].BatchId);
        }

        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        publisher.Batches.Should().ContainSingle();
        publisher.Batches.Single().Events.Select(x => x.Entry.Id).Should().Equal(92_002);

        await using (var verification = Factory.Services.CreateAsyncScope())
        {
            var remaining = await verification
                .ServiceProvider.GetRequiredService<AppDbContext>()
                .AuditOutbox.AsNoTracking()
                .Where(x => x.Region == region)
                .ToListAsync(token);
            remaining.Should().ContainSingle().Which.Id.Should().Be(92_001);
        }
    }

    [Fact]
    public async Task RepeatedPublicationFailureQuarantinesTheBatch()
    {
        var token = TestContext.Current.CancellationToken;
        const string region = "audit-max-attempts-region";
        await SeedAsync([CreateMessage(93_001, region)], token);
        var publisher = new RecordingPublisher(failures: 2);
        await using var scope = Factory.Services.CreateAsyncScope();
        var processor = CreateProcessor(
            scope,
            publisher,
            region,
            new AuditPublisherOptions
            {
                BatchSize = 100,
                LeaseSeconds = 30,
                MaxAttempts = 2,
            }
        );

        await processor
            .Invoking(x => x.ProcessOneAsync(token))
            .Should()
            .ThrowAsync<InvalidOperationException>();
        await processor
            .Invoking(x => x.ProcessOneAsync(token))
            .Should()
            .ThrowAsync<InvalidOperationException>();
        (await processor.ProcessOneAsync(token)).Should().BeFalse();

        await using var verification = Factory.Services.CreateAsyncScope();
        var quarantined = await verification
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .AuditOutbox.SingleAsync(x => x.Region == region, token);
        quarantined.AttemptCount.Should().Be(2);
        quarantined.QuarantinedAtUtc.Should().NotBeNull();
    }

    private async Task SeedAsync(
        IReadOnlyList<AuditOutboxMessage> messages,
        CancellationToken cancellationToken
    )
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db
            .AuditOutbox.Where(x => messages.Select(m => m.Region).Contains(x.Region))
            .ExecuteDeleteAsync(cancellationToken);
        db.AuditOutbox.AddRange(messages);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static AuditOutboxProcessor CreateProcessor(
        AsyncServiceScope scope,
        IAuditLogPublisher publisher,
        string region,
        AuditPublisherOptions? options = null
    )
    {
        return new AuditOutboxProcessor(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            publisher,
            new TestAuditEnvironment(region),
            Options.Create(
                options ?? new AuditPublisherOptions { BatchSize = 100, LeaseSeconds = 30 }
            ),
            TimeProvider.System
        );
    }

    private static AuditOutboxMessage CreateMessage(long id, string region) =>
        new()
        {
            Id = id,
            Environment = "test",
            Region = region,
            OccurredAtUtc = DateTime.UtcNow.AddSeconds(id % 100),
            CreatedAtUtc = DateTime.UtcNow,
            Payload = JsonSerializer.Serialize(
                new AuditEventEnvelope
                {
                    Environment = "test",
                    Region = region,
                    InstanceId = 7,
                    Entry = new AuditLogEntry
                    {
                        Id = id,
                        Action = "test.action",
                        MessageType = "TestCommand",
                        Outcome = AuditLogOutcome.Succeeded,
                        OccurredAtUtc = DateTime.UtcNow,
                        Duration = TimeSpan.Zero,
                    },
                }
            ),
        };

    private sealed class TestAuditEnvironment(string region) : IAuditEnvironment
    {
        public string Environment => "test";
        public string Region => region;
        public int InstanceId => 0;
    }

    private sealed class RecordingPublisher(int failures = 0) : IAuditLogPublisher
    {
        private int remainingFailures = failures;

        public ConcurrentQueue<AuditLogBatch> Batches { get; } = [];

        public Task PublishAsync(AuditLogBatch batch, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Decrement(ref remainingFailures) >= 0)
                throw new InvalidOperationException("simulated publication failure");

            Batches.Enqueue(batch);
            return Task.CompletedTask;
        }
    }
}
