using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Api.Hubs;
using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using Okidoki.Kafka;
using Okidoki.Kafka.Outbox;

namespace Okidoki.Api.Tests.Tests.Integration.Realtime;

[Collection(SqlIntegrationCollection.Name)]
public sealed class KafkaRealtimeOutboxTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task DurableNotificationIsPublishedAndRemovedFromOutbox()
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await database.KafkaOutbox.ExecuteDeleteAsync(token);
        var producer = new RecordingRealTimeEnvelopeProducer();
        var notifier = new KafkaRealTimeNotifier(
            producer,
            scope.ServiceProvider.GetRequiredService<IRealTimeRecipientSource>(),
            scope.ServiceProvider.GetRequiredService<IGuildAuthorizationService>(),
            database);

        await notifier.FriendRequestSentAsync(
            321,
            new User { Id = 123, Username = "sender" },
            token);

        var stored = await database.KafkaOutbox.AsNoTracking().SingleAsync(token);
        stored.EventType.Should().Be(RealTimeEventTypes.FriendRequest);
        database.ChangeTracker.Clear();

        var processor = new KafkaSqlOutboxProcessor(
            database,
            producer,
            new KafkaSqlOutboxProcessorOptions(),
            TimeProvider.System);
        (await processor.ProcessOneAsync(token)).Should().BeTrue();

        producer.Last.EventId.Should().Be(stored.EventId);
        producer.Last.Payload.RecipientIds.Should().Equal(321L);
        (await database.KafkaOutbox.AsNoTracking().CountAsync(token)).Should().Be(0);
    }

    [Fact]
    public void ConsumerGroupIsUniqueForEachInstance()
    {
        var first = new KafkaConsumerOptions
        {
            BootstrapServers = "localhost:9092",
            Topic = "test",
            InstanceId = 17,
            GroupIdPrefix = "okidoki",
        };
        var second = new KafkaConsumerOptions
        {
            BootstrapServers = "localhost:9092",
            Topic = "test",
            InstanceId = 18,
            GroupIdPrefix = "okidoki",
        };

        first.GetGroupId().Should().Be("okidoki.17");
        second.GetGroupId().Should().NotBe(first.GetGroupId());
    }
}
