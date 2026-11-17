using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.Data;
using Okidoki.Redis;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Okidoki.Api.Tests;

public sealed class GuildAuthorizationOutboxTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task OutboxPersistsChangesAndRetriesFailedRedisWrites()
    {
        await using var redis = new RedisBuilder("redis:7.4-alpine").Build();
        await redis.StartAsync(TestContext.Current.CancellationToken);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.GetConnectionString());
        var store = new RedisGuildAuthorizationStore(connection, "outbox-test");
        var token = TestContext.Current.CancellationToken;

        var owner = await RegisterAsync("outbox-owner");
        var member = await RegisterAsync("outbox-member");
        var guild = await owner.CreateGuild("outbox");
        var invitation = await owner.CreateGuildInvitation(guild.Id, 1);
        await member.JoinGuild(invitation.Code);
        var role = await owner.CreateRole(guild.Id, "moderator", Permissions.KickUser);

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var guildService = scope.ServiceProvider.GetRequiredService<IGuildService>();
        (await guildService.AssignRoleAsync(member.UserId, role.Id, token)).Should().BeTrue();
        var pending = await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token);
        pending.Should().BeGreaterThanOrEqualTo(4);

        var redisKey = $"outbox-test:authorization:guild:v1:{guild.Id}";
        await connection.GetDatabase().StringSetAsync(redisKey, "wrong redis type");
        var processor = new GuildAuthorizationOutboxProcessor(db, store);
        await processor.Invoking(x => x.ProcessOneAsync(token)).Should().ThrowAsync<RedisServerException>();
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(pending);
        await connection.GetDatabase().KeyDeleteAsync(redisKey);

        while (await processor.ProcessOneAsync(token)) { }

        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(0);
        var snapshot = await store.GetAsync(guild.Id);
        snapshot.Should().NotBeNull();
        snapshot.OwnerId.Should().Be(owner.UserId);
        snapshot.MemberIds.Should().BeEquivalentTo([owner.UserId, member.UserId]);
        snapshot.Roles.Single(x => x.RoleId == role.Id).MemberIds.Should().BeEquivalentTo([member.UserId]);

        (await guildService.UnassignRoleAsync(member.UserId, role.Id, token)).Should().BeTrue();
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await store.GetAsync(guild.Id))!.Roles.Single(x => x.RoleId == role.Id).MemberIds.Should().BeEmpty();

        await using (var rollbackScope = Factory.Services.CreateAsyncScope())
        {
            var rollbackDb = rollbackScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var repository = rollbackScope.ServiceProvider.GetRequiredService<IGuildRepository>();
            await using var transaction = await rollbackDb.Database.BeginTransactionAsync(token);
            (await repository.AssignRoleAsync(member.UserId, role.Id, token)).Should().Be(guild.Id);
            (await rollbackDb.GuildAuthorizationOutbox.CountAsync(token)).Should().Be(1);
            await transaction.RollbackAsync(token);
        }

        await using (var verificationScope = Factory.Services.CreateAsyncScope())
        {
            var verificationDb = verificationScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var repository = verificationScope.ServiceProvider.GetRequiredService<IGuildRepository>();
            (await verificationDb.GuildAuthorizationOutbox.CountAsync(token)).Should().Be(0);
            var membership = await repository.GetMembershipAsync(member.UserId, guild.Id, token);
            membership!.Roles.Should().NotContain(x => x.Id == role.Id);
        }

        const long missingGuildId = -1;
        var oldSnapshot = new GuildAuthorizationSnapshot(missingGuildId, owner.UserId, [owner.UserId], []);
        (await store.SetAsync(oldSnapshot, 1)).Should().BeTrue();
        db.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage
        {
            GuildId = missingGuildId,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(token);
        await using (var competingScope = Factory.Services.CreateAsyncScope())
        {
            var competingDb = competingScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var transaction = await competingDb.Database.BeginTransactionAsync(token);
            await competingDb.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = 'Okidoki.GuildAuthorizationOutbox',
                    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
                IF @result < 0 THROW 50000, 'Could not acquire test lock', 1;
                """, token);
            (await processor.ProcessOneAsync(token)).Should().BeFalse();
            (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(1);
            await transaction.RollbackAsync(token);
        }
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await store.GetAsync(missingGuildId)).Should().BeNull();
        (await store.SetAsync(oldSnapshot, 1)).Should().BeFalse();

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261114104150_permissions flag", token);
        await migrator.MigrateAsync(null, token);
        (await db.GuildAuthorizationOutbox.AsNoTracking()
            .Select(x => x.GuildId).ToListAsync(token)).Should().Contain(guild.Id);
    }
}
