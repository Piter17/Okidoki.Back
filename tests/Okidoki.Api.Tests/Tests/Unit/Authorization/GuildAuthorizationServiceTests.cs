using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Exceptions;
using Okidoki.App.Infrastructure.Base;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Tests.Tests.Unit.Authorization;

public sealed class GuildAuthorizationServiceTests
{
    [Theory]
    [InlineData(GuildPermissions.ReadContent)]
    [InlineData(GuildPermissions.SendMessages | GuildPermissions.SendAttachments)]
    [InlineData(GuildPermissions.PingEveryone)]
    public async Task ContentPermissionsUseCache(GuildPermissions permission)
    {
        var sql = new Source(null);
        var cache = new Source(new GuildAuthorizationData(1, true, permission));
        var service = new GuildAuthorizationService(sql, cache);

        await service.EnsurePermissionAsync(
            2,
            3,
            permission,
            TestContext.Current.CancellationToken
        );

        sql.Calls.Should().Be(0);
        cache.Calls.Should().Be(1);
    }

    [Theory]
    [InlineData(GuildPermissions.KickUser)]
    [InlineData(GuildPermissions.BanUser)]
    [InlineData(GuildPermissions.CreateChannels)]
    [InlineData(GuildPermissions.RemoveChannels)]
    [InlineData(GuildPermissions.CreateInvitation)]
    [InlineData(GuildPermissions.Admin)]
    [InlineData(GuildPermissions.ManageProfile)]
    [InlineData(GuildPermissions.ReadContent | GuildPermissions.KickUser)]
    [InlineData(GuildPermissions.None)]
    [InlineData((GuildPermissions)(1L << 40))]
    public async Task AdministrativeMixedAndUnknownPermissionsUseSql(GuildPermissions permission)
    {
        var sql = new Source(new GuildAuthorizationData(1, true, GuildPermissions.None));
        var cache = new Source(new GuildAuthorizationData(1, true, permission));
        var service = new GuildAuthorizationService(sql, cache);

        if (permission == GuildPermissions.None)
            await service.EnsurePermissionAsync(
                2,
                3,
                permission,
                TestContext.Current.CancellationToken
            );
        else
            await service
                .Invoking(x =>
                    x.EnsurePermissionAsync(2, 3, permission, TestContext.Current.CancellationToken)
                )
                .Should()
                .ThrowAsync<GuildPermissionDeniedException>();

        sql.Calls.Should().Be(1);
        cache.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(GuildPermissions.ReadContent | GuildPermissions.SendMessages)]
    [InlineData(GuildPermissions.KickUser | GuildPermissions.BanUser)]
    [InlineData(GuildPermissions.Admin)]
    public async Task AdministratorHasAllPermissionsFromTheSelectedSource(
        GuildPermissions permission
    )
    {
        var source = new Source(new GuildAuthorizationData(1, true, GuildPermissions.Admin));
        var service = new GuildAuthorizationService(source, source);

        await service.EnsurePermissionAsync(
            2,
            3,
            permission,
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task AdministratorMustStillBeAMember()
    {
        var source = new Source(new GuildAuthorizationData(1, false, GuildPermissions.Admin));
        var service = new GuildAuthorizationService(source, source);

        await service
            .Invoking(x =>
                x.EnsurePermissionAsync(
                    2,
                    3,
                    GuildPermissions.KickUser,
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task AdministratorFlagUsesTheSelectedSourcesState()
    {
        var sql = new Source(new GuildAuthorizationData(1, true, GuildPermissions.None));
        var cache = new Source(new GuildAuthorizationData(1, true, GuildPermissions.Admin));
        var service = new GuildAuthorizationService(sql, cache);
        var token = TestContext.Current.CancellationToken;

        await service.EnsurePermissionAsync(2, 3, GuildPermissions.SendMessages, token);
        await service
            .Invoking(x => x.EnsurePermissionAsync(2, 3, GuildPermissions.KickUser, token))
            .Should()
            .ThrowAsync<GuildPermissionDeniedException>();
        await service
            .Invoking(x => x.EnsurePermissionAsync(2, 3, GuildPermissions.Admin, token))
            .Should()
            .ThrowAsync<GuildPermissionDeniedException>();
    }

    [RequiresPermission(GuildPermissions.CreateInvitation)]
    private sealed record AdministrativeOperation(long GuildId) : IGuildAdministrativeOperation;

    private sealed record MissingPermissionOperation(long GuildId) : IGuildAdministrativeOperation;

    [Fact]
    public async Task AdministrativeGuardUsesGuildIdAndRequiresDeclaredPermission()
    {
        var source = new Source(
            new GuildAuthorizationData(1, true, GuildPermissions.CreateInvitation)
        );
        var authorization = new GuildAuthorizationService(source, source);
        var context = new UserContext { UserId = 2 };
        var guard = new GuildAdministrativeGuard<AdministrativeOperation>(context, authorization);

        (
            await guard.DecideAsync(
                new AdministrativeOperation(3),
                TestContext.Current.CancellationToken
            )
        )
            .IsDenied.Should()
            .BeFalse();
        source.LastUserId.Should().Be(2);
        source.LastGuildId.Should().Be(3);

        var missing = new GuildAdministrativeGuard<MissingPermissionOperation>(
            context,
            authorization
        );
        await missing
            .Invoking(x =>
                x.DecideAsync(
                    new MissingPermissionOperation(3),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GuildProfileCommandRequiresManageProfilePermission()
    {
        var source = new Source(new GuildAuthorizationData(1, true, GuildPermissions.None));
        var authorization = new GuildAuthorizationService(source, source);
        var guard = new GuildAdministrativeGuard<UpdateGuildNameCommand>(
            new UserContext { UserId = 2 },
            authorization
        );
        var command = new UpdateGuildNameCommand(3, "New name");

        (await guard.DecideAsync(command, TestContext.Current.CancellationToken))
            .IsDenied.Should()
            .BeTrue();
        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.ManageProfile);
        (await guard.DecideAsync(command, TestContext.Current.CancellationToken))
            .IsDenied.Should()
            .BeFalse();
        source.Data = new GuildAuthorizationData(1, false, GuildPermissions.ManageProfile);
        (await guard.DecideAsync(command, TestContext.Current.CancellationToken))
            .IsDenied.Should()
            .BeTrue();
    }

    [Fact]
    public async Task LiteBusDispatchRunsAdministrativeGuard()
    {
        var source = new Source(new GuildAuthorizationData(1, true, GuildPermissions.None));
        var services = new ServiceCollection();
        services.AddSingleton<IUserContext>(new UserContext { UserId = 2 });
        services.AddSingleton<IGuildAuthorizationService>(
            new GuildAuthorizationService(source, source)
        );
        services.AddSingleton<AdministrativeDispatchProbe>();
        services.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(c =>
                c.RegisterFromAssembly(typeof(GuildAdministrativeGuard<>).Assembly)
            );
            liteBus.AddCommands(c =>
                c.RegisterFromAssembly(typeof(AdministrativeTestCommand).Assembly)
            );
        });
        using var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<ICommandMediator>();

        await mediator
            .Invoking(x =>
                x.SendAsync(new AdministrativeTestCommand(3), TestContext.Current.CancellationToken)
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        source.LastGuildId.Should().Be(3);
        provider.GetRequiredService<AdministrativeDispatchProbe>().Calls.Should().Be(0);

        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.Admin);
        await mediator.SendAsync(
            new AdministrativeTestCommand(3),
            TestContext.Current.CancellationToken
        );
        provider.GetRequiredService<AdministrativeDispatchProbe>().Calls.Should().Be(1);
    }

    private sealed class Source(GuildAuthorizationData? data) : IGuildAuthorizationDataSource
    {
        public int Calls { get; private set; }
        public long LastUserId { get; private set; }
        public long LastGuildId { get; private set; }
        public GuildAuthorizationData? Data { get; set; } = data;

        public Task<GuildAuthorizationData?> GetAsync(
            long userId,
            long guildId,
            CancellationToken cancellationToken = default
        )
        {
            Calls++;
            LastUserId = userId;
            LastGuildId = guildId;
            return Task.FromResult(Data);
        }

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }
}

[RequiresPermission(GuildPermissions.Admin)]
public sealed record AdministrativeTestCommand(long GuildId)
    : ICommand,
        IGuildAdministrativeOperation;

public sealed class AdministrativeDispatchProbe
{
    public int Calls { get; set; }
}

public sealed class AdministrativeTestHandler(AdministrativeDispatchProbe probe)
    : ICommandHandler<AdministrativeTestCommand>
{
    public Task HandleAsync(
        AdministrativeTestCommand message,
        CancellationToken cancellationToken = default
    )
    {
        probe.Calls++;
        return Task.CompletedTask;
    }
}

