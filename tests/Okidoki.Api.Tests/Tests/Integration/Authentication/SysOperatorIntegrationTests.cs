using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Okidoki.Api.Initialization;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests.Tests.Integration.Authentication;

[Collection(SqlIntegrationCollection.Name)]
public sealed class SysOperatorIntegrationTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task RoleMembershipIsCheckedOnEveryRequest()
    {
        var token = TestContext.Current.CancellationToken;
        var reader = new RecordingAuditLogReader();
        using var webFactory = CreateFactory(reader);
        var user = await RegisterAsync(webFactory, "system-admin-live-role");
        using var client = CreateAuthenticatedClient(webFactory, user.AccessToken);

        (await client.GetAsync("/api/admin/audit", token)).StatusCode.Should().Be(
            HttpStatusCode.Forbidden
        );
        var regularIdentity = await GetIdentityAsync(client, token);
        regularIdentity.GetProperty("systemRoles").GetArrayLength().Should().Be(0);

        await SetSysOperatorRoleAsync(webFactory, user.UserId, enabled: true, token);
        var sysOperatorIdentity = await GetIdentityAsync(client, token);
        sysOperatorIdentity
            .GetProperty("systemRoles")
            .EnumerateArray()
            .Should()
            .ContainSingle(role => role.GetString() == nameof(SystemRole.SysOperator));
        (
            await client.GetAsync(
                "/api/admin/audit"
                    + "?actorId=actor-1"
                    + "&action=security.test"
                    + "&targetKind=user"
                    + "&targetId=42"
                    + "&outcome=Failed"
                    + "&from=2026-11-30T00%3A00%3A00Z"
                    + "&to=2026-12-01T00%3A00%3A00Z"
                    + "&beforeId=900"
                    + "&limit=17",
                token
            )
        )
            .StatusCode.Should()
            .Be(HttpStatusCode.OK);

        reader.LastQuery.Should().NotBeNull();
        var query = reader.LastQuery!;
        query.ActorId.Should().Be("actor-1");
        query.Action.Should().Be("security.test");
        query.TargetKind.Should().Be("user");
        query.TargetId.Should().Be("42");
        query.Outcome.Should().Be(AuditLogOutcome.Failed);
        query.FromUtc.Should().Be(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));
        query.ToUtc.Should().Be(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        query.BeforeId.Should().Be(900);
        query.Limit.Should().Be(17);

        await SetSysOperatorRoleAsync(webFactory, user.UserId, enabled: false, token);
        (await client.GetAsync("/api/admin/audit", token)).StatusCode.Should().Be(
            HttpStatusCode.Forbidden
        );
    }

    [Fact]
    public async Task TokenIssuedByOneInstanceIsAcceptedByAnother()
    {
        var token = TestContext.Current.CancellationToken;
        var keyRingPath = Path.Combine(
            Path.GetTempPath(),
            $"okidoki-dataprotection-{Guid.NewGuid():N}"
        );
        var applicationName = $"Okidoki.Tests.{Guid.NewGuid():N}";
        try
        {
            var firstReader = new RecordingAuditLogReader();
            var secondReader = new RecordingAuditLogReader();
            using var first = CreateFactory(firstReader, keyRingPath, applicationName);
            using var second = CreateFactory(secondReader, keyRingPath, applicationName);
            var user = await RegisterAsync(first, "system-admin-shared-token");
            await SetSysOperatorRoleAsync(first, user.UserId, enabled: true, token);

            using var secondClient = CreateAuthenticatedClient(second, user.AccessToken);
            (await secondClient.GetAsync("/api/admin/audit", token)).StatusCode.Should().Be(
                HttpStatusCode.OK
            );
            secondReader.LastQuery.Should().NotBeNull();
        }
        finally
        {
            if (Directory.Exists(keyRingPath))
                Directory.Delete(keyRingPath, recursive: true);
        }
    }

    [Fact]
    public async Task CliRoleChangesAreAuditedAndIdempotent()
    {
        var token = TestContext.Current.CancellationToken;
        var user = await RegisterAsync("system-admin-cli");
        var configuration = BuildCliConfiguration();

        (await SystemRoleCommand.RunAsync(["grant", user.UserId.ToString()], configuration))
            .Should()
            .Be(0);
        (await SystemRoleCommand.RunAsync(["grant", user.UserId.ToString()], configuration))
            .Should()
            .Be(0);
        (await SystemRoleCommand.RunAsync(["revoke", user.UserId.ToString()], configuration))
            .Should()
            .Be(0);

        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Identity>>();
        var identity = await users.FindByIdAsync(user.UserId.ToString());
        identity.Should().NotBeNull();
        (await users.IsInRoleAsync(identity!, nameof(SystemRole.SysOperator))).Should().BeFalse();

        var envelopes = await scope
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .AuditOutbox.AsNoTracking()
            .Where(x =>
                x.Payload.Contains("system.role.grant")
                || x.Payload.Contains("system.role.revoke")
            )
            .OrderBy(x => x.Id)
            .Select(x => x.Payload)
            .ToListAsync(token);
        var events = envelopes
            .Select(x => JsonSerializer.Deserialize<AuditEventEnvelope>(x))
            .OfType<AuditEventEnvelope>()
            .ToList();
        events.Select(x => x.Entry.Action).Should().Equal(
            "system.role.grant",
            "system.role.grant",
            "system.role.revoke"
        );
        events[0].Entry.Properties["changed"].Should().Be("True");
        events[1].Entry.Properties["changed"].Should().Be("False");
        events[2].Entry.Properties["changed"].Should().Be("True");
        events.Should().OnlyContain(x =>
            x.Entry.ActorKind == "operator"
            && x.Entry.ActorId == "system-role-cli"
            && x.Entry.TargetId == user.UserId.ToString()
            && x.Entry.Properties["role"] == nameof(SystemRole.SysOperator)
        );
    }

    [Fact]
    public async Task SystemRoleMigrationRenamesInPlaceAndPreservesAssignments()
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = Factory.Services.CreateAsyncScope();
        var factoryDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var connectionString = new SqlConnectionStringBuilder(
            factoryDb.Database.GetConnectionString()
        )
        {
            InitialCatalog = $"SystemRoleMigrationTest_{Guid.NewGuid():N}",
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        await using var db = new AppDbContext(options);
        var migrator = db.GetService<IMigrator>();
        const string previousMigration = "20261201135318_RepairAuditOutboxQuarantine";
        try
        {
            await migrator.MigrateAsync(previousMigration, token);
            await db.Database.ExecuteSqlRawAsync(
                """
                SET IDENTITY_INSERT [AspNetRoles] ON;
                INSERT INTO [AspNetRoles] ([Id], [Name], [NormalizedName])
                VALUES (10, N'Administrator', N'ADMINISTRATOR');
                SET IDENTITY_INSERT [AspNetRoles] OFF;

                INSERT INTO [AspNetRoleClaims] ([RoleId], [ClaimType], [ClaimValue])
                VALUES (10, N'scope', N'audit.read');

                INSERT INTO [AspNetUsers] (
                    [Id], [EmailConfirmed], [PhoneNumberConfirmed],
                    [TwoFactorEnabled], [LockoutEnabled], [AccessFailedCount]
                )
                VALUES (1, 0, 0, 0, 0, 0);
                INSERT INTO [AspNetUserRoles] ([UserId], [RoleId]) VALUES (1, 10);
                """,
                token
            );

            await migrator.MigrateAsync(null, token);

            var role = await db.Roles.SingleAsync(x => x.Id == 10, token);
            role.Name.Should().Be(nameof(SystemRole.SysOperator));
            role.NormalizedName.Should().Be(nameof(SystemRole.SysOperator).ToUpperInvariant());
            (await db.UserRoles.CountAsync(x => x.RoleId == 10, token)).Should().Be(1);
            (await db.RoleClaims.CountAsync(x => x.RoleId == 10, token)).Should().Be(1);

            await migrator.MigrateAsync(previousMigration, token);
            role = await db.Roles.SingleAsync(x => x.Id == 10, token);
            role.Name.Should().Be("Administrator");
            role.NormalizedName.Should().Be("ADMINISTRATOR");

            await db.Database.ExecuteSqlRawAsync(
                """
                SET IDENTITY_INSERT [AspNetRoles] ON;
                INSERT INTO [AspNetRoles] ([Id], [Name], [NormalizedName])
                VALUES (11, N'SysOperator', N'SYSOPERATOR');
                SET IDENTITY_INSERT [AspNetRoles] OFF;
                """,
                token
            );
            await migrator
                .Invoking(x => x.MigrateAsync(null, token))
                .Should()
                .ThrowAsync<SqlException>()
                .WithMessage("*SysOperator already exists*");
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateFactory(
        RecordingAuditLogReader reader,
        string? keyRingPath = null,
        string? applicationName = null
    ) =>
        Factory.WithWebHostBuilder(builder =>
        {
            if (keyRingPath is not null)
            {
                builder.UseSetting(
                    "Authentication:DataProtection:KeyRingPath",
                    keyRingPath
                );
                builder.UseSetting(
                    "Authentication:DataProtection:ApplicationName",
                    applicationName
                );
                builder.UseSetting("AppConfig:RequireSharedAuthentication", "true");
            }
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAuditLogReader>();
                services.AddSingleton<IAuditLogReader>(reader);
            });
        });

    private static async Task<UserClient> RegisterAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> webFactory,
        string profileName
    )
    {
        using var session = ApiClientSession.Create(webFactory);
        var response = await session.Auth.RegisterAsync(
            new Okidoki.Client.Model.AnonymusRegistrationRequest(profileName),
            TestContext.Current.CancellationToken
        );
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await UserClient.CreateAsync(webFactory, response.Ok()!);
    }

    private static HttpClient CreateAuthenticatedClient(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> webFactory,
        string token
    )
    {
        var client = webFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        return client;
    }

    private static async Task SetSysOperatorRoleAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> webFactory,
        long userId,
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        await using var scope = webFactory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Identity>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var user = await users.FindByIdAsync(userId.ToString());
        user.Should().NotBeNull();
        if (enabled && !await roles.RoleExistsAsync(nameof(SystemRole.SysOperator)))
        {
            (await roles.CreateAsync(new ApplicationRole(nameof(SystemRole.SysOperator))))
                .Succeeded.Should()
                .BeTrue();
        }
        var result = enabled
            ? await users.AddToRoleAsync(user!, nameof(SystemRole.SysOperator))
            : await users.RemoveFromRoleAsync(user!, nameof(SystemRole.SysOperator));
        result.Succeeded.Should().BeTrue();
    }

    private static async Task<JsonElement> GetIdentityAsync(
        HttpClient client,
        CancellationToken cancellationToken
    )
    {
        using var response = await client.GetAsync("/api/User", cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    private IConfiguration BuildCliConfiguration()
    {
        using var scope = Factory.Services.CreateScope();
        var connectionString = scope
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .Database.GetDbConnection()
            .ConnectionString;
        return new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] = connectionString,
                    ["Audit:Environment"] = "development",
                    ["Audit:Region"] = "local",
                    ["AppConfig:InstanceId"] = "77",
                    ["Identity:User:AllowedUserNameCharacters"] =
                        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+#",
                }
            )
            .Build();
    }
}

internal sealed class RecordingAuditLogReader : IAuditLogReader
{
    public AuditLogQuery? LastQuery { get; private set; }

    public Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        AuditLogQuery query,
        CancellationToken cancellationToken = default
    )
    {
        LastQuery = query;
        IReadOnlyList<AuditLogEntry> entries = [];
        return Task.FromResult(entries);
    }
}
