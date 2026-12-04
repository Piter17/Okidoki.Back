using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.Api.Hubs;
using Okidoki.Api.Initialization;
using Okidoki.Api.Tests.Tests.Unit.Messaging;
using Okidoki.App.Contracts;
using Okidoki.App.Exceptions;
using Okidoki.App.Infrastructure.Base;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using Okidoki.Redis;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Okidoki.Api.Tests.Tests.Integration.Guilds;

[Collection(SqlIntegrationCollection.Name)]
public sealed class GuildAuthorizationOutboxTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [RequiresPermission(GuildPermissions.ReadContent | GuildPermissions.PingEveryone)]
    private sealed record MultiPermissionOperation(long ChannelId) : IGuildChannelOperation;

    [Fact]
    public async Task NewRolesAreOrderedImmediatelyAboveEveryone()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("role-priority-owner");
        var guild = await owner.Guilds.Create("role-priority");
        var first = await owner.Guilds.CreateRole(guild.Id, "first", GuildPermissions.None);
        var second = await owner.Guilds.CreateRole(guild.Id, "second", GuildPermissions.None);
        var third = await owner.Guilds.CreateRole(guild.Id, "third", GuildPermissions.None);

        var roles = (await owner.Guilds.Get(guild.Id)).Roles!;
        roles
            .Select(role => role.Id)
            .Should()
            .Equal(
                first.Id,
                second.Id,
                third.Id,
                guild.Roles!.Single(role => role.IsEveryone == true).Id
            );
        roles.Select(role => role.Priority).Should().Equal(3, 2, 1, 0);

        (await owner.Guilds.RemoveRoleStatus(second.Id, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        var replacement = await owner.Guilds.CreateRole(
            guild.Id,
            "replacement",
            GuildPermissions.None
        );
        roles = (await owner.Guilds.Get(guild.Id)).Roles!;
        roles
            .Select(role => role.Id)
            .Should()
            .Equal(
                first.Id,
                third.Id,
                replacement.Id,
                guild.Roles!.Single(role => role.IsEveryone == true).Id
            );
        roles.Select(role => role.Priority).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task EveryoneIsImplicitProtectedAndConsistentInSqlAndRedis()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("implicit-owner");
        var member = await RegisterAsync("implicit-member");
        var outsider = await RegisterAsync("implicit-outsider");
        var guild = await owner.Guilds.Create("implicit-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);
        var everyone = guild.Roles!.Single(role => role.Name == "everyone");
        var extra = await owner.Guilds.CreateRole(guild.Id, "extra", GuildPermissions.PingEveryone);
        everyone.IsEveryone.Should().BeTrue();
        extra.IsEveryone.Should().BeFalse();
        (await owner.Guilds.AssignRoleStatus(extra.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);

        (await owner.Guilds.AssignRoleStatus(everyone.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.UnassignRoleStatus(everyone.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.RemoveRoleStatus(everyone.Id, token))
            .Should()
            .Be(HttpStatusCode.NotFound);
        (await owner.Guilds.CreateRoleStatus(guild.Id, " Everyone ", token))
            .Should()
            .Be(HttpStatusCode.BadRequest);

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IGuildRepository>();
        var memberships = await db
            .GuildUsers.AsNoTracking()
            .Include(x => x.Roles)
            .Where(x => x.GuildId == guild.Id)
            .ToListAsync(token);
        memberships.Should().HaveCount(2);
        memberships.SelectMany(x => x.Roles).Should().NotContain(role => role.Id == everyone.Id);
        (await db.GuildRoles.SingleAsync(x => x.Id == everyone.Id, token))
            .IsEveryone.Should()
            .BeTrue();
        await using var redis = new RedisBuilder("redis:7.4-alpine").Build();
        await redis.StartAsync(token);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(
            redis.GetConnectionString()
        );
        var store = new RedisGuildAuthorizationStore(connection, "implicit-test");
        var processor = new GuildAuthorizationOutboxProcessor(db, store);
        while (await processor.ProcessOneAsync(token)) { }
        var snapshot = await store.GetAsync(guild.Id);
        snapshot.Should().NotBeNull();
        snapshot
            .EveryonePermissions.Should()
            .Be(
                GuildPermissions.ReadContent
                    | GuildPermissions.SendMessages
                    | GuildPermissions.SendAttachments
            );
        snapshot.Roles.Should().NotContain(role => role.RoleId == everyone.Id);

        using var metrics = new GuildAuthorizationMetrics();
        var sql = new SqlGuildAuthorizationDataSource(repository);
        var cached = new RedisGuildAuthorizationDataSource(store, metrics);
        foreach (var userId in new[] { owner.UserId, member.UserId, outsider.UserId })
            (await cached.GetAsync(userId, guild.Id, token))
                .Should()
                .BeEquivalentTo(await sql.GetAsync(userId, guild.Id, token));
        (await cached.GetGuildMembersAsync(guild.Id, token))
            .Should()
            .BeEquivalentTo(await sql.GetGuildMembersAsync(guild.Id, token));
        (await sql.GetAsync(member.UserId, guild.Id, token))!
            .Permissions.Should()
            .HaveFlag(GuildPermissions.PingEveryone | GuildPermissions.SendMessages);
    }

    [Fact]
    public async Task EveryoneMigrationValidatesLegacyDataAndPreservesAssignmentsOnRollback()
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var factoryDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var connectionString = new SqlConnectionStringBuilder(
            factoryDb.Database.GetConnectionString()
        )
        {
            InitialCatalog = $"ImplicitEveryoneTest_{Guid.NewGuid():N}",
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        await using var db = new AppDbContext(options);
        var migrator = db.GetService<IMigrator>();
        const string previousMigration = "20261117195830_GuildAuthorizationOutbox";
        try
        {
            await migrator.MigrateAsync(previousMigration, token);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO [AspNetUsers] ([Id], [EmailConfirmed], [PhoneNumberConfirmed], [TwoFactorEnabled], [LockoutEnabled], [AccessFailedCount])
                VALUES (1, 0, 0, 0, 0, 0), (2, 0, 0, 0, 0, 0);
                INSERT INTO [Accounts] ([Id], [Username]) VALUES (1, N'owner'), (2, N'member');
                INSERT INTO [GuildProfiles] ([Id], [Name]) VALUES (10, N'test');
                INSERT INTO [Guilds] ([Id], [GuildProfileId], [OwnerId]) VALUES (10, 10, 1);
                INSERT INTO [GuildMembership] ([GuildId], [UserId]) VALUES (10, 1), (10, 2);
                """,
                token
            );
            await migrator
                .Invoking(x => x.MigrateAsync(null, token))
                .Should()
                .ThrowAsync<SqlException>()
                .WithMessage("*exactly one role named everyone*");

            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO [GuildRoles] ([Id], [GuildId], [Name], [Permissions])
                VALUES (100, 10, N'everyone', 3), (101, 10, N'everyone', 0);
                """,
                token
            );
            await migrator
                .Invoking(x => x.MigrateAsync(null, token))
                .Should()
                .ThrowAsync<SqlException>()
                .WithMessage("*exactly one role named everyone*");

            await db.Database.ExecuteSqlRawAsync(
                """
                DELETE FROM [GuildRoles] WHERE [Id] = 101;
                INSERT INTO [GuildRoles] ([Id], [GuildId], [Name], [Permissions])
                VALUES (102, 10, N'extra', 128), (103, 10, N'other', 0);
                INSERT INTO [GuildMembershipRole] ([GuildId], [UserId], [RoleId]) VALUES (10, 1, 100), (10, 2, 102);
                """,
                token
            );
            await migrator.MigrateAsync(null, token);
            (await db.GuildRoles.SingleAsync(x => x.Id == 100, token)).IsEveryone.Should().BeTrue();
            (await db.GuildRoles.OrderBy(x => x.Id).Select(x => x.Priority).ToListAsync(token))
                .Should()
                .Equal(0, 1, 2);
            var source = new SqlGuildAuthorizationDataSource(
                new Okidoki.Infrastructure.Repositories.GuildRepository(db)
            );
            (await source.GetAsync(2, 10, token))!
                .Permissions.Should()
                .Be(
                    GuildPermissions.ReadContent
                        | GuildPermissions.SendMessages
                        | GuildPermissions.PingEveryone
                );
            (await db.GuildAuthorizationOutbox.CountAsync(x => x.GuildId == 10, token))
                .Should()
                .Be(1);
            var roles = await db.GuildUsers.AsNoTracking().Include(x => x.Roles).ToListAsync(token);
            roles.Single(x => x.UserId == 1).Roles.Should().BeEmpty();
            roles.Single(x => x.UserId == 2).Roles.Select(x => x.Id).Should().Equal(102);

            await migrator.MigrateAsync(previousMigration, token);
            var assignments = await db
                .Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS [Value] FROM [GuildMembershipRole] WHERE [RoleId] = 100"
                )
                .SingleAsync(token);
            assignments.Should().Be(2);
            (await db.GuildAuthorizationOutbox.CountAsync(x => x.GuildId == 10, token))
                .Should()
                .Be(2);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task OutboxMonitorEmitsPendingCountAndOldestAge()
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var baseline = await db.GuildAuthorizationOutbox.LongCountAsync(token);
        var message = new GuildAuthorizationOutboxMessage
        {
            GuildId = -1,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-2),
        };
        db.GuildAuthorizationOutbox.Add(message);
        await db.SaveChangesAsync(token);

        var measurements = new ConcurrentDictionary<(Meter Meter, string Name), double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == GuildAuthorizationMetrics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>(
            (instrument, value, _, _) => measurements[(instrument.Meter, instrument.Name)] = value
        );
        listener.SetMeasurementEventCallback<double>(
            (instrument, value, _, _) => measurements[(instrument.Meter, instrument.Name)] = value
        );
        listener.Start();
        var metrics = Factory.Services.GetRequiredService<GuildAuthorizationMetrics>();
        using var worker = new GuildAuthorizationOutboxMonitorWorker(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            metrics,
            NullLogger<GuildAuthorizationOutboxMonitorWorker>.Instance
        );
        try
        {
            await worker.StartAsync(token);
            var elapsed = Stopwatch.StartNew();
            Meter[] samples;
            do
            {
                listener.RecordObservableInstruments();
                samples = measurements
                    .Where(item =>
                        item.Key.Name == "guild_authorization.outbox.pending"
                        && item.Value == baseline + 1
                    )
                    .Select(item => item.Key.Meter)
                    .ToArray();
                if (samples.Length > 0)
                    break;
                await Task.Delay(TimeSpan.FromMilliseconds(100), token);
            } while (elapsed.Elapsed < TimeSpan.FromSeconds(15));

            samples.Should().ContainSingle();
            measurements[(samples[0], "guild_authorization.outbox.oldest_age")]
                .Should()
                .BeGreaterThan(119);
            measurements[(samples[0], "guild_authorization.outbox.sample_age")]
                .Should()
                .BeLessThan(15);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            db.GuildAuthorizationOutbox.Remove(message);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task OutboxMonitorReportsSamplingFailureWithoutAnEmptyQueueMeasurement()
    {
        var token = TestContext.Current.CancellationToken;
        var failure = new TaskCompletionSource<Meter>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var sampledMeters = new ConcurrentDictionary<Meter, byte>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == GuildAuthorizationMetrics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>(
            (instrument, _, _, _) =>
            {
                if (instrument.Name == "guild_authorization.outbox.sample_errors")
                    failure.TrySetResult(instrument.Meter);
                if (instrument.Name == "guild_authorization.outbox.pending")
                    sampledMeters[instrument.Meter] = 0;
            }
        );
        listener.Start();
        using var metrics = new GuildAuthorizationMetrics();
        using var services = new ServiceCollection()
            .AddScoped<GuildAuthorizationOutboxMonitor>(_ =>
                throw new InvalidOperationException("SQL is unavailable.")
            )
            .BuildServiceProvider();
        using var worker = new GuildAuthorizationOutboxMonitorWorker(
            services.GetRequiredService<IServiceScopeFactory>(),
            metrics,
            NullLogger<GuildAuthorizationOutboxMonitorWorker>.Instance
        );
        try
        {
            await worker.StartAsync(token);
            var meter = await failure.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            listener.RecordObservableInstruments();
            sampledMeters.Should().NotContainKey(meter);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task RebuildCommandRestoresAllOrOneGuildAndReportsPublicationFailure()
    {
        var token = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:7.4-alpine").Build();
        await redis.StartAsync(token);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(
            redis.GetConnectionString()
        );
        var store = new RedisGuildAuthorizationStore(connection, "rebuild-test");
        var owner = await RegisterAsync("rebuild-owner");
        var firstGuild = await owner.Guilds.Create("rebuild-first");
        var secondGuild = await owner.Guilds.Create("rebuild-second");

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var processor = new GuildAuthorizationOutboxProcessor(db, store);
        while (await processor.ProcessOneAsync(token)) { }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] = db.Database.GetConnectionString(),
                    ["ConnectionStrings:Redis"] = redis.GetConnectionString(),
                    ["GuildAuthorizationRedis:KeyPrefix"] = "rebuild-test",
                }
            )
            .Build();
        var firstKey = $"rebuild-test:authorization:guild:v1:{firstGuild.Id}";
        var secondKey = $"rebuild-test:authorization:guild:v1:{secondGuild.Id}";
        await connection.GetDatabase().KeyDeleteAsync(firstKey);
        await connection.GetDatabase().KeyDeleteAsync(secondKey);

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add(typeof(GuildAuthorizationRebuildCommand).Assembly.Location);
        startInfo.ArgumentList.Add("rebuild-guild-authorization");
        startInfo.ArgumentList.Add("all");
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ConnectionStrings__AppDb"] = db.Database.GetConnectionString();
        startInfo.Environment["ConnectionStrings__Redis"] = redis.GetConnectionString();
        startInfo.Environment["GuildAuthorizationRedis__KeyPrefix"] = "rebuild-test";
        using var command = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the rebuild command.");
        try
        {
            var outputTask = command.StandardOutput.ReadToEndAsync(token);
            var errorTask = command.StandardError.ReadToEndAsync(token);
            await command.WaitForExitAsync(token);
            var commandOutput = await outputTask;
            var commandError = await errorTask;
            command.ExitCode.Should().Be(0, commandError);
            commandOutput.Should().Contain("Rebuild entries have been published.");
        }
        finally
        {
            if (!command.HasExited)
            {
                command.Kill(entireProcessTree: true);
                await command.WaitForExitAsync(CancellationToken.None);
            }
        }
        (await store.GetAsync(firstGuild.Id))!.OwnerId.Should().Be(owner.UserId);
        (await store.GetAsync(secondGuild.Id))!.OwnerId.Should().Be(owner.UserId);

        await connection.GetDatabase().KeyDeleteAsync(firstKey);
        await connection.GetDatabase().KeyDeleteAsync(secondKey);
        (
            await GuildAuthorizationRebuildCommand.RunAsync(
                ["guild", firstGuild.Id.ToString()],
                configuration
            )
        )
            .Should()
            .Be(0);
        (await store.GetAsync(firstGuild.Id))!.OwnerId.Should().Be(owner.UserId);
        (await store.GetAsync(secondGuild.Id)).Should().BeNull();

        await connection.GetDatabase().KeyDeleteAsync(firstKey);
        await connection.GetDatabase().StringSetAsync(firstKey, "wrong redis type");
        (
            await GuildAuthorizationRebuildCommand.RunAsync(
                ["guild", firstGuild.Id.ToString()],
                configuration
            )
        )
            .Should()
            .Be(1);
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(1);
        await connection.GetDatabase().KeyDeleteAsync(firstKey);
        (
            await GuildAuthorizationRebuildCommand.RunAsync(
                ["guild", firstGuild.Id.ToString()],
                configuration
            )
        )
            .Should()
            .Be(0);
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(0);
        (await store.GetAsync(firstGuild.Id))!.OwnerId.Should().Be(owner.UserId);

        const long deletedGuildId = long.MaxValue;
        (
            await store.SetAsync(
                new GuildAuthorizationSnapshot(
                    deletedGuildId,
                    owner.UserId,
                    [owner.UserId],
                    GuildPermissions.None,
                    []
                ),
                1
            )
        )
            .Should()
            .BeTrue();
        (
            await GuildAuthorizationRebuildCommand.RunAsync(
                ["guild", deletedGuildId.ToString()],
                configuration
            )
        )
            .Should()
            .Be(0);
        (await store.GetAsync(deletedGuildId)).Should().BeNull();
        (
            await store.SetAsync(
                new GuildAuthorizationSnapshot(
                    deletedGuildId,
                    owner.UserId,
                    [owner.UserId],
                    GuildPermissions.None,
                    []
                ),
                1
            )
        )
            .Should()
            .BeFalse();

        (await GuildAuthorizationRebuildCommand.RunAsync(["guild", "0"], configuration))
            .Should()
            .Be(2);
    }

    [Fact]
    public async Task GuardUsesPublishedRedisSnapshotAfterRoleChanges()
    {
        var token = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:7.4-alpine").Build();
        await redis.StartAsync(token);
        await using var redisFactory = Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting((GuildAuthorizationRedis x) => x.Enabled, true);
            builder.UseSetting((GuildAuthorizationRedis x) => x.AuthorizationEnabled, true);
            builder.UseSetting((GuildAuthorizationRedis x) => x.KeyPrefix, "guard-outbox-test");
            builder.UseSetting("ConnectionStrings:Redis", redis.GetConnectionString());
        });

        var owner = await RegisterAsync("guard-outbox-owner");
        var member = await RegisterAsync("guard-outbox-member");
        var outsider = await RegisterAsync("guard-outbox-outsider");
        var guild = await owner.Guilds.Create("guard-outbox");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);
        var readRole = await owner.Guilds.CreateRole(
            guild.Id,
            "read",
            GuildPermissions.ReadContent
        );
        var pingRole = await owner.Guilds.CreateRole(
            guild.Id,
            "ping",
            GuildPermissions.PingEveryone
        );
        var kickRole = await owner.Guilds.CreateRole(guild.Id, "kick", GuildPermissions.KickUser);
        var sendRole = await owner.Guilds.CreateRole(
            guild.Id,
            "send",
            GuildPermissions.SendMessages
        );
        var adminRole = await owner.Guilds.CreateRole(guild.Id, "admin", GuildPermissions.Admin);

        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);

        await using var scope = redisFactory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services
            .GetRequiredService<IGuildAuthorizationDataSource>()
            .Should()
            .BeOfType<RedisGuildAuthorizationDataSource>();
        var db = services.GetRequiredService<AppDbContext>();
        var processor = services.GetRequiredService<GuildAuthorizationOutboxProcessor>();
        var authorization = services.GetRequiredService<IGuildAuthorizationService>();
        var context = new UserContext { UserId = member.UserId };
        var recipientSource = services.GetRequiredService<IRealTimeRecipientSource>();
        var guard = new GuildChannelGuard<MultiPermissionOperation>(
            context,
            recipientSource,
            authorization
        );
        var operation = new MultiPermissionOperation(guild.Channels!.First().Id);
        var messageGuard = new GuildChannelGuard<PostMessageCommand>(
            context,
            recipientSource,
            authorization
        );
        var message = new PostMessageCommand(operation.ChannelId, "hello");
        var producer = new RecordingRealTimeEnvelopeProducer();
        var notifier = new KafkaRealTimeNotifier(producer, recipientSource, authorization);
        var chatMessage = new ChatMessage
        {
            Id = 42,
            ChannelId = operation.ChannelId,
            SenderId = owner.UserId,
            Content = "hello",
        };
        var caller = new TestHubCallerContext(member.UserId, token);
        var typingHub = new RealTimeHub(
            services.GetRequiredService<IUserPresence>(),
            recipientSource,
            notifier,
            authorization,
            services.GetRequiredService<LiteBus.Commands.Abstractions.ICommandMediator>()
        )
        {
            Context = caller,
        };

        await authorization.EnsurePermissionAsync(
            owner.UserId,
            guild.Id,
            GuildPermissions.KickUser,
            token
        );
        await typingHub
            .Invoking(x => x.Typing(operation.ChannelId))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*No Redis authorization snapshot exists*");
        await notifier
            .Invoking(x => x.AddMessageAsync(operation.ChannelId, chatMessage, token))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*No Redis authorization snapshot exists*");
        producer.EventCount.Should().Be(0);
        await guard
            .Invoking(x => x.DecideAsync(operation, token))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*No Redis authorization snapshot exists*");

        while (await processor.ProcessOneAsync(token)) { }
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(0);
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();

        (await owner.Guilds.AssignRoleStatus(adminRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        await authorization.EnsurePermissionAsync(
            member.UserId,
            guild.Id,
            GuildPermissions.KickUser,
            token
        );
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeTrue();
        await notifier.AddMessageAsync(operation.ChannelId, chatMessage, token);
        producer.Last.Payload.RecipientIds.Should().BeEquivalentTo([owner.UserId]);
        while (await processor.ProcessOneAsync(token)) { }
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeFalse();
        await notifier.AddMessageAsync(operation.ChannelId, chatMessage, token);
        producer.Last.Payload.RecipientIds.Should().BeEquivalentTo([owner.UserId, member.UserId]);
        (await owner.Guilds.UnassignRoleStatus(adminRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        await authorization
            .Invoking(x =>
                x.EnsurePermissionAsync(member.UserId, guild.Id, GuildPermissions.KickUser, token)
            )
            .Should()
            .ThrowAsync<GuildPermissionDeniedException>();
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeFalse();
        await notifier.EditMessageAsync(operation.ChannelId, chatMessage, token);
        producer.Last.Payload.RecipientIds.Should().BeEquivalentTo([owner.UserId, member.UserId]);
        while (await processor.ProcessOneAsync(token)) { }
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeTrue();
        await notifier.EditMessageAsync(operation.ChannelId, chatMessage, token);
        producer.Last.Payload.RecipientIds.Should().BeEquivalentTo([owner.UserId]);

        (await owner.Guilds.AssignRoleStatus(kickRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        await authorization.EnsurePermissionAsync(
            member.UserId,
            guild.Id,
            GuildPermissions.KickUser,
            token
        );
        while (await processor.ProcessOneAsync(token)) { }
        (await owner.Guilds.UnassignRoleStatus(kickRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        var staleSnapshot = await services
            .GetRequiredService<IGuildAuthorizationDataSource>()
            .GetAsync(member.UserId, guild.Id, token);
        staleSnapshot!.Permissions.HasFlag(GuildPermissions.KickUser).Should().BeTrue();
        await authorization
            .Invoking(x =>
                x.EnsurePermissionAsync(member.UserId, guild.Id, GuildPermissions.KickUser, token)
            )
            .Should()
            .ThrowAsync<GuildPermissionDeniedException>();
        while (await processor.ProcessOneAsync(token)) { }

        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeTrue();
        (await owner.Guilds.AssignRoleStatus(sendRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeTrue();
        await typingHub
            .Invoking(x => x.Typing(operation.ChannelId))
            .Should()
            .ThrowAsync<Microsoft.AspNetCore.SignalR.HubException>();
        while (await processor.ProcessOneAsync(token)) { }
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeFalse();
        await typingHub.Typing(operation.ChannelId);
        producer.Last.EventType.Should().Be(RealTimeEventTypes.Typing);
        producer.Last.Payload.RecipientIds.Should().BeEquivalentTo([owner.UserId]);
        (await owner.Guilds.UnassignRoleStatus(sendRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeFalse();
        await typingHub.Typing(operation.ChannelId);
        while (await processor.ProcessOneAsync(token)) { }
        (await messageGuard.DecideAsync(message, token)).IsDenied.Should().BeTrue();
        var eventsBeforeDenial = producer.EventCount;
        await typingHub
            .Invoking(x => x.Typing(operation.ChannelId))
            .Should()
            .ThrowAsync<Microsoft.AspNetCore.SignalR.HubException>();
        producer.EventCount.Should().Be(eventsBeforeDenial);

        (await owner.Guilds.AssignRoleStatus(readRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();

        (await owner.Guilds.AssignRoleStatus(pingRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeFalse();

        (await owner.Guilds.UnassignRoleStatus(pingRole.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeFalse();
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();

        context.UserId = owner.UserId;
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeFalse();
        context.UserId = outsider.UserId;
        (await guard.DecideAsync(operation, token)).IsDenied.Should().BeTrue();
        (await guard.DecideAsync(new MultiPermissionOperation(-1), token))
            .IsDenied.Should()
            .BeTrue();
    }

    [Fact]
    public async Task OutboxPersistsChangesAndRetriesFailedRedisWrites()
    {
        await using var redis = new RedisBuilder("redis:7.4-alpine").Build();
        await redis.StartAsync(TestContext.Current.CancellationToken);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(
            redis.GetConnectionString()
        );
        var store = new RedisGuildAuthorizationStore(connection, "outbox-test");
        var token = TestContext.Current.CancellationToken;

        var owner = await RegisterAsync("outbox-owner");
        var member = await RegisterAsync("outbox-member");
        var guild = await owner.Guilds.Create("outbox");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await member.Guilds.Join(invitation.Code);
        var role = await owner.Guilds.CreateRole(guild.Id, "moderator", GuildPermissions.KickUser);

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await owner.Guilds.AssignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        var pending = await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token);
        pending.Should().BeGreaterThanOrEqualTo(4);

        var redisKey = $"outbox-test:authorization:guild:v1:{guild.Id}";
        await connection.GetDatabase().StringSetAsync(redisKey, "wrong redis type");
        var processor = new GuildAuthorizationOutboxProcessor(db, store);
        await processor
            .Invoking(x => x.ProcessOneAsync(token))
            .Should()
            .ThrowAsync<RedisServerException>();
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(pending);
        await connection.GetDatabase().KeyDeleteAsync(redisKey);

        while (await processor.ProcessOneAsync(token)) { }

        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(0);
        var snapshot = await store.GetAsync(guild.Id);
        snapshot.Should().NotBeNull();
        snapshot.OwnerId.Should().Be(owner.UserId);
        snapshot.MemberIds.Should().BeEquivalentTo([owner.UserId, member.UserId]);
        snapshot
            .Roles.Single(x => x.RoleId == role.Id)
            .MemberIds.Should()
            .BeEquivalentTo([member.UserId]);

        (await owner.Guilds.UnassignRoleStatus(role.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await store.GetAsync(guild.Id))!
            .Roles.Single(x => x.RoleId == role.Id)
            .MemberIds.Should()
            .BeEmpty();

        await using (var rollbackScope = Factory.Services.CreateAsyncScope())
        {
            var rollbackDb = rollbackScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var repository =
                rollbackScope.ServiceProvider.GetRequiredService<IGuildRoleRepository>();
            await using var transaction = await rollbackDb.Database.BeginTransactionAsync(token);
            var state = await repository.LoadHierarchyAsync(
                guild.Id,
                owner.UserId,
                member.UserId,
                null,
                token
            );
            state!
                .Members.Single(x => x.UserId == member.UserId)
                .Roles.Add(state.Roles.Single(x => x.Id == role.Id));
            await repository.SaveAssignmentAsync(guild.Id, token);
            (await rollbackDb.GuildAuthorizationOutbox.CountAsync(token)).Should().Be(1);
            await transaction.RollbackAsync(token);
        }

        await using (var verificationScope = Factory.Services.CreateAsyncScope())
        {
            var verificationDb =
                verificationScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var repository =
                verificationScope.ServiceProvider.GetRequiredService<IGuildRepository>();
            (await verificationDb.GuildAuthorizationOutbox.CountAsync(token)).Should().Be(0);
            var membership = await repository.GetMembershipAsync(member.UserId, guild.Id, token);
            membership!.Roles.Should().NotContain(x => x.Id == role.Id);
        }

        (await owner.Guilds.KickUserStatus(guild.Id, member.UserId, token))
            .Should()
            .Be(HttpStatusCode.NoContent);
        (await db.GuildAuthorizationOutbox.AsNoTracking().CountAsync(token)).Should().Be(1);
        (await processor.ProcessOneAsync(token)).Should().BeTrue();
        (await store.GetAsync(guild.Id))!.MemberIds.Should().NotContain(member.UserId);

        const long missingGuildId = -1;
        var oldSnapshot = new GuildAuthorizationSnapshot(
            missingGuildId,
            owner.UserId,
            [owner.UserId],
            GuildPermissions.None,
            []
        );
        (await store.SetAsync(oldSnapshot, 1)).Should().BeTrue();
        db.GuildAuthorizationOutbox.Add(
            new GuildAuthorizationOutboxMessage
            {
                GuildId = missingGuildId,
                CreatedAtUtc = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync(token);
        await using (var competingScope = Factory.Services.CreateAsyncScope())
        {
            var competingDb = competingScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var transaction = await competingDb.Database.BeginTransactionAsync(token);
            await competingDb.Database.ExecuteSqlRawAsync(
                """
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = 'Okidoki.GuildAuthorizationOutbox',
                    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
                IF @result < 0 THROW 50000, 'Could not acquire test lock', 1;
                """,
                token
            );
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
        (await db.GuildAuthorizationOutbox.AsNoTracking().Select(x => x.GuildId).ToListAsync(token))
            .Should()
            .Contain(guild.Id);
    }
}

