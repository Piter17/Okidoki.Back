using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Tests;

[Collection(SqlIntegrationCollection.Name)]
public sealed class AuditLogIntegrationTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task SucceededCommandIsAuditedWithActorAndTarget()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("audit-owner");
        var guild = await owner.Guilds.Create("audit-guild");

        await owner.Guilds.CreateChannel(guild.Id, "audit-channel", token);

        var entry = (await QueryAsync(new AuditLogQuery { ActorId = owner.UserId.ToString(), Action = "guild.channel.create" }))
            .Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(AuditLogOutcome.Succeeded);
        entry.ActorKind.Should().Be("user");
        entry.Category.Should().Be("guild");
        entry.TargetKind.Should().Be("guild");
        entry.TargetId.Should().Be(guild.Id.ToString());
        entry.MessageType.Should().Contain("CreateGuildChannelCommand");
    }

    [Fact]
    public async Task DeniedCommandIsAuditedAlthoughItsChangesAreRolledBack()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("audit-denied-owner");
        var outsider = await RegisterAsync("audit-denied-outsider");
        var guild = await owner.Guilds.Create("audit-denied-guild");

        (await outsider.Guilds.KickUserStatus(guild.Id, owner.UserId, token)).Should().Be(HttpStatusCode.NotFound);

        var entry = (await QueryAsync(new AuditLogQuery { ActorId = outsider.UserId.ToString() }))
            .Should().ContainSingle(x => x.Action == "guild.member.kick").Subject;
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

        (await owner.Channels.SendMessage(channel.Id, "hello", token)).Status.Should().Be(HttpStatusCode.OK);

        (await QueryAsync(new AuditLogQuery { ActorId = owner.UserId.ToString() }))
            .Should().NotBeEmpty()
            .And.NotContain(x => x.MessageType.Contains("PostMessageCommand"));
        (await QueryAsync(new AuditLogQuery { Action = "auth.register-anonymous", Limit = 500 }))
            .Should().NotBeEmpty()
            .And.OnlyContain(x => x.ActorId == null && x.Outcome == AuditLogOutcome.Succeeded);
    }

    private async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(AuditLogQuery query)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAuditLogReader>()
            .QueryAsync(query, TestContext.Current.CancellationToken);
    }
}
