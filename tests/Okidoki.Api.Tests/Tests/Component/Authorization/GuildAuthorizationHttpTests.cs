using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Okidoki.Api.Extensions;
using Okidoki.Api.Tests.Tests.Unit.Guilds;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Client.Model;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.RealTime;
using AuditLogEntry = Okidoki.Domain.Entities.AuditLogEntry;
using AuditLogOutcome = Okidoki.Domain.Entities.AuditLogOutcome;

namespace Okidoki.Api.Tests.Tests.Component.Authorization;

public sealed class GuildAuthorizationHttpTests
{
    [Fact]
    public async Task DeniedGuildRequestsReturnNotFoundButAuthorizationErrorsRemainServerErrors()
    {
        var source = new AuthorizationSource();
        var audit = new InMemoryAuditLogWriter();
        var repository = DispatchProxy.Create<
            IGuildRepository,
            GuildCommandPipelineTests.GuildRepositoryProxy
        >();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(
                "ConnectionStrings:AppDb",
                "Server=not-used;Database=NoDatabaseTest;User Id=unused;Password=unused;TrustServerCertificate=True"
            );
            builder.UseSetting("ConnectionStrings:BlobStorage", "UseDevelopmentStorage=true");
            builder.UseSetting("AppConfig:RequireRealtimeServices", "false");
            builder.UseSetting((ImageStorageOptions x) => x.Provider, ImageStorageProvider.Azure);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IGuildRepository>();
                services.AddSingleton(repository);
                services.RemoveAll<IGuildAuthorizationService>();
                services.AddSingleton<IGuildAuthorizationService>(
                    new GuildAuthorizationService(source, source)
                );
                services.RemoveAll<IAuditLogWriter>();
                services.AddSingleton<IAuditLogWriter>(audit);
                services.RemoveAll<IUserPresence>();
                services.AddSingleton<IUserPresence, InMemoryUserPresence>();
                services.RemoveAll<IRealTimeNotifier>();
                services.AddSingleton(
                    DispatchProxy.Create<
                        IRealTimeNotifier,
                        GuildCommandPipelineTests.NotifierProxy
                    >()
                );
                services
                    .AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = "test";
                        options.DefaultChallengeScheme = "test";
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ =>
                    { });
                services.PostConfigure<AuthorizationOptions>(options =>
                {
                    options.DefaultPolicy = new AuthorizationPolicyBuilder("test")
                        .RequireAuthenticatedUser()
                        .Build();
                    options.FallbackPolicy = options.DefaultPolicy;
                });
            });
        });
        var token = TestContext.Current.CancellationToken;
        using var api = ApiClientSession.Create(factory);

        source.Data = new GuildAuthorizationData(1, false, GuildPermissions.None);
        var denied = await api.Guilds.GetGuildByIdAsync(5, token);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
        denied.RawContent.Should().BeEmpty();

        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.ReadContent);
        var allowed = await api.Guilds.GetGuildByIdAsync(5, token);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        var deniedUpdate = await api.Guilds.UpdateNameAsync(
            5,
            new UpdateGuildNameRequest("Updated"),
            token
        );
        deniedUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);

        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.ManageProfile);
        var allowedUpdate = await api.Guilds.UpdateNameAsync(
            5,
            new UpdateGuildNameRequest("Updated"),
            token
        );
        allowedUpdate.StatusCode.Should().Be(HttpStatusCode.OK);
        audit
            .Entries.Where(x => x.Action == "guild.profile.rename")
            .Select(x => x.Outcome)
            .Should()
            .Equal(AuditLogOutcome.Denied, AuditLogOutcome.Succeeded);

        using var anonymousApi = ApiClientSession.Create(factory, configureHttpClient: builder =>
            builder.AddHttpMessageHandler(() => new AddTestHeaderHandler())
        );
        var anonymous = await anonymousApi.Guilds.GetGuildByIdAsync(5, token);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        source.Fail = true;
        var failed = await api.Guilds.GetGuildByIdAsync(5, token);
        failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    private sealed class AddTestHeaderHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            request.Headers.Add("X-Test-Anonymous", "true");
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class InMemoryAuditLogWriter : IAuditLogWriter
    {
        public ConcurrentQueue<AuditLogEntry> Entries { get; } = new();

        public Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
        {
            Entries.Enqueue(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class AuthorizationSource : IGuildAuthorizationDataSource
    {
        public GuildAuthorizationData? Data { get; set; }
        public bool Fail { get; set; }

        public Task<GuildAuthorizationData?> GetAsync(
            long userId,
            long guildId,
            CancellationToken cancellationToken = default
        )
        {
            if (Fail)
                throw new InvalidOperationException("Authorization unavailable");
            return Task.FromResult(Data);
        }

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    public sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.ContainsKey("X-Test-Anonymous"))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "2")], "test");
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), "test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}

