using System.Net;
using System.Net.Http.Json;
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
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Tests;

public sealed class GuildAuthorizationHttpTests
{
    [Fact]
    public async Task DeniedGuildRequestsReturnNotFoundButAuthorizationErrorsRemainServerErrors()
    {
        var source = new AuthorizationSource();
        var repository = DispatchProxy.Create<IGuildRepository, GuildCommandPipelineTests.GuildRepositoryProxy>();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:AppDb", "Server=localhost;Database=Test;User Id=unused;Password=unused;TrustServerCertificate=True");
            builder.UseSetting("ConnectionStrings:BlobStorage", "UseDevelopmentStorage=true");
            builder.UseSetting((ImageStorageOptions x) => x.Provider, ImageStorageProvider.Azure);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IGuildRepository>();
                services.AddSingleton(repository);
                services.RemoveAll<IGuildAuthorizationService>();
                services.AddSingleton<IGuildAuthorizationService>(new GuildAuthorizationService(source, source));
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "test";
                    options.DefaultChallengeScheme = "test";
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ => { });
                services.PostConfigure<AuthorizationOptions>(options =>
                {
                    options.DefaultPolicy = new AuthorizationPolicyBuilder("test").RequireAuthenticatedUser().Build();
                    options.FallbackPolicy = options.DefaultPolicy;
                });
            });
        });
        using var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;

        source.Data = new GuildAuthorizationData(1, false, GuildPermissions.None);
        using var denied = await client.GetAsync("/api/guilds/5", token);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await denied.Content.ReadAsStringAsync(token)).Should().BeEmpty();

        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.ReadContent);
        using var allowed = await client.GetAsync("/api/guilds/5", token);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        using var deniedUpdate = await client.PatchAsJsonAsync("/api/guilds/5/name", new { name = "Updated" }, token);
        deniedUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);

        source.Data = new GuildAuthorizationData(1, true, GuildPermissions.ManageProfile);
        using var allowedUpdate = await client.PatchAsJsonAsync("/api/guilds/5/name", new { name = "Updated" }, token);
        allowedUpdate.StatusCode.Should().Be(HttpStatusCode.OK);

        using var anonymousRequest = new HttpRequestMessage(HttpMethod.Get, "/api/guilds/5");
        anonymousRequest.Headers.Add("X-Test-Anonymous", "true");
        using var anonymous = await client.SendAsync(anonymousRequest, token);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        source.Fail = true;
        using var failed = await client.GetAsync("/api/guilds/5", token);
        failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    private sealed class AuthorizationSource : IGuildAuthorizationDataSource
    {
        public GuildAuthorizationData? Data { get; set; }
        public bool Fail { get; set; }

        public Task<GuildAuthorizationData?> GetAsync(long userId, long guildId, CancellationToken cancellationToken = default)
        {
            if (Fail)
                throw new InvalidOperationException("Authorization unavailable");
            return Task.FromResult(Data);
        }

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    public sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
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
