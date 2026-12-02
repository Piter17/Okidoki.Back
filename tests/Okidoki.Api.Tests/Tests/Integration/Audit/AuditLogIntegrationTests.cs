using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests.Tests.Integration.Audit;

[Collection(SqlIntegrationCollection.Name)]
public sealed class AuditLogIntegrationTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task SucceededCommandIsAuditedWithActorAndTarget()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("audit-owner");
        var guild = await owner.Guilds.Create("audit-guild");

        await owner.Guilds.CreateChannel(guild.Id, "audit-channel", token);

        var entry = (
            await QueryAsync(
                new AuditLogQuery
                {
                    ActorId = owner.UserId.ToString(),
                    Action = "guild.channel.create",
                }
            )
        )
            .Should()
            .ContainSingle()
            .Subject;
        entry.Outcome.Should().Be(AuditLogOutcome.Succeeded);
        entry.ActorKind.Should().Be("user");
        entry.Category.Should().Be("guild");
        entry.TargetKind.Should().Be("guild");
        entry.TargetId.Should().Be(guild.Id.ToString());
        entry.MessageType.Should().Contain("CreateGuildChannelCommand");
        var envelope = (
            await QueryEnvelopesAsync(
                new AuditLogQuery
                {
                    ActorId = owner.UserId.ToString(),
                    Action = "guild.channel.create",
                }
            )
        )
            .Should()
            .ContainSingle()
            .Subject;
        envelope.Environment.Should().Be("development");
        envelope.Region.Should().Be("local");
        envelope.InstanceId.Should().Be(42);
    }

    [Fact]
    public async Task DeniedCommandIsAuditedAlthoughItsChangesAreRolledBack()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("audit-denied-owner");
        var outsider = await RegisterAsync("audit-denied-outsider");
        var guild = await owner.Guilds.Create("audit-denied-guild");

        (await outsider.Guilds.KickUserStatus(guild.Id, owner.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);

        var entry = (await QueryAsync(new AuditLogQuery { ActorId = outsider.UserId.ToString() }))
            .Should()
            .ContainSingle(x => x.Action == "guild.member.kick")
            .Subject;
        entry.Outcome.Should().Be(AuditLogOutcome.Denied);
        entry.TargetKind.Should().Be("guild-member");
        entry.TargetId.Should().Be($"{guild.Id}:{owner.UserId}");
    }

    [Fact]
    public async Task ExemptCommandsAreNotAuditedAndAnonymousCommandsHaveNoActor()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("audit-exempt-owner");
        var guild = await owner.Guilds.Create("audit-exempt-guild");
        var channel = await owner.Guilds.CreateChannel(guild.Id, "audit-exempt-channel", token);

        (await owner.Channels.SendMessage(channel.Id, "hello", token))
            .Status.Should()
            .Be(HttpStatusCode.OK);

        (await QueryAsync(new AuditLogQuery { ActorId = owner.UserId.ToString() }))
            .Should()
            .NotBeEmpty()
            .And.NotContain(x => x.MessageType.Contains("PostMessageCommand"));
        (await QueryAsync(new AuditLogQuery { Action = "auth.register-anonymous", Limit = 500 }))
            .Should()
            .NotBeEmpty()
            .And.OnlyContain(x => x.ActorId == null && x.Outcome == AuditLogOutcome.Succeeded);
    }

    [Fact]
    public async Task NonSuccessfulAuditSurvivesRequestCancellation()
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancellation.Cancel();
        var id = 90_000_000_001;
        var entry = new AuditLogEntry
        {
            Id = id,
            Action = "test.denied",
            Outcome = AuditLogOutcome.Denied,
            MessageType = "CancelledRequestCommand",
            OccurredAtUtc = DateTime.UtcNow,
            Duration = TimeSpan.Zero,
        };
        await using var scope = Factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditLogWriter>();

        await writer.AppendAsync(entry, cancellation.Token);

        var persisted = await scope
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .AuditOutbox.AsNoTracking()
            .SingleAsync(x => x.Id == id, token);
        persisted.Region.Should().Be("local");
    }

    private async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(AuditLogQuery query)
    {
        return (await QueryEnvelopesAsync(query)).Select(x => x.Entry).ToList();
    }

    private async Task<IReadOnlyList<AuditEventEnvelope>> QueryEnvelopesAsync(AuditLogQuery query)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var messages = await scope
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .AuditOutbox.AsNoTracking()
            .ToListAsync(TestContext.Current.CancellationToken);
        return messages
            .Select(x => JsonSerializer.Deserialize<AuditEventEnvelope>(x.Payload))
            .Where(x => x is not null)
            .Select(x => x!)
            .Where(x =>
                (query.ActorId is null || x.Entry.ActorId == query.ActorId)
                && (query.Action is null || x.Entry.Action == query.Action)
                && (query.TargetKind is null || x.Entry.TargetKind == query.TargetKind)
                && (query.TargetId is null || x.Entry.TargetId == query.TargetId)
                && (query.Outcome is null || x.Entry.Outcome == query.Outcome)
            )
            .OrderByDescending(x => x.Entry.Id)
            .Take(Math.Clamp(query.Limit, 1, 500))
            .ToList();
    }
}
