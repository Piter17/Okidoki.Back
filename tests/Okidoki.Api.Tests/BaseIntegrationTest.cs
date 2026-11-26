
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Services;
using Okidoki.Client.Api;
using Okidoki.Client.Client;
using Okidoki.Client.Extensions;
using Okidoki.Client.Model;
using Okidoki.Domain.Entities;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.Data;
using System.Net;

namespace Okidoki.Api.Tests;

public class BaseIntegrationTest(ApiWebApplicationFactory factory,
    ITestOutputHelper output)
{
    protected ApiWebApplicationFactory Factory { get; } = factory;
    protected ITestOutputHelper Output { get; } = output;
    private IAuthApi AuthApi { get; } = CreateAuthApi(factory);
    protected readonly IOnlineCache cache = factory.Services.GetRequiredService<IOnlineCache>();

    private static IAuthApi CreateAuthApi(ApiWebApplicationFactory factory)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(options =>
        {
            options.AddTokens(new BearerToken("test-token"));
            options.UseProvider<RateLimitProvider<BearerToken>, BearerToken>();
            options.AddApiHttpClients(
                client => client.BaseAddress = factory.Server.BaseAddress,
                builder => builder.ConfigurePrimaryHttpMessageHandler(() => factory.Server.CreateHandler()));
        });

        return services.BuildServiceProvider().GetRequiredService<IAuthApi>();
    }

    protected async Task ReinitCache()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var loader = scope.ServiceProvider.GetRequiredService<ICacheLoader>();
        await loader.InitAsync();
    }

    protected async Task SetEveryonePermissionsAsync(long guildId, GuildPermissions permissions, CancellationToken token)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await db.GuildRoles.SingleAsync(x => x.GuildId == guildId && x.IsEveryone, token);
        role.Permissions = permissions;
        db.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage
        {
            GuildId = guildId,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(token);
        var repository = scope.ServiceProvider.GetRequiredService<IGuildRepository>();
        await cache.InitGuildAsync(await repository.GetCacheAsync(guildId, token));
    }

    protected Task<UserClient> CreateUserInstance(Okidoki.Client.Model.AccessTokenResponse accessTokenResponse)
    {
        return UserClient.CreateAsync(Factory, accessTokenResponse);
    }

    protected async Task<UserClient> RegisterAsync(string profileName)
    {
        var result = await AuthApi.RegisterAsync(new AnonymusRegistrationRequest(profileName));
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var accessToken = result.Ok();
        accessToken.Should().NotBeNull();

        return await CreateUserInstance(accessToken);
    }

    protected async Task<UserClient> LoginAsync(
        string email,
        string password)
    {
        var response = await AuthApi.PostLoginAsync(new LoginRequest(email, password));
        response.IsSuccessStatusCode.Should().BeTrue(
            $"Login failed with {response.StatusCode}: {response.RawContent}");

        var accessToken = response.Ok();
        accessToken.Should().NotBeNull();

        return await CreateUserInstance(accessToken);
    }

    protected async Task DeleteAccountsAsync(params string[] profileNames)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Identity>>();
        var userIds = await db.Accounts
            .Where(x => profileNames.Contains(x.Nickname!))
            .Select(x => x.Id)
            .ToListAsync();

        var ownedGuilds = await db.Guilds
            .Where(x => userIds.Contains(x.OwnerId))
            .ToListAsync();
        db.Guilds.RemoveRange(ownedGuilds);
        await db.SaveChangesAsync();

        foreach (var userId in userIds)
        {
            var identity = await userManager.FindByIdAsync(userId.ToString());
            if (identity is not null)
            {
                var result = await userManager.DeleteAsync(identity);
                result.Succeeded.Should().BeTrue(string.Join(", ", result.Errors.Select(x => x.Description)));
            }
        }
    }
}
