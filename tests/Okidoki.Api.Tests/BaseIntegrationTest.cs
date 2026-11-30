using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Client.Model;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests;

public class BaseIntegrationTest(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : IDisposable
{
    protected ApiWebApplicationFactory Factory { get; } = factory;
    protected ITestOutputHelper Output { get; } = output;
    private ApiClientSession AuthClient { get; } = ApiClientSession.Create(factory);
    private List<UserClient> Users { get; } = [];
    protected readonly IOnlineCache cache = factory.Services.GetRequiredService<IOnlineCache>();

    protected async Task ReinitCache()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var loader = scope.ServiceProvider.GetRequiredService<ICacheLoader>();
        await loader.InitAsync();
    }

    protected async Task SetEveryonePermissionsAsync(
        long guildId,
        GuildPermissions permissions,
        CancellationToken token
    )
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await db.GuildRoles.SingleAsync(
            x => x.GuildId == guildId && x.IsEveryone,
            token
        );
        role.Permissions = permissions;
        db.GuildAuthorizationOutbox.Add(
            new GuildAuthorizationOutboxMessage
            {
                GuildId = guildId,
                CreatedAtUtc = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync(token);
        var repository = scope.ServiceProvider.GetRequiredService<IGuildRepository>();
        await cache.InitGuildAsync(await repository.GetCacheAsync(guildId, token));
    }

    protected async Task<UserClient> CreateUserInstance(
        Okidoki.Client.Model.AccessTokenResponse accessTokenResponse
    )
    {
        var user = await UserClient.CreateAsync(Factory, accessTokenResponse);
        Users.Add(user);
        return user;
    }

    protected async Task<UserClient> RegisterAsync(string profileName)
    {
        var result = await AuthClient.Auth.RegisterAsync(new AnonymusRegistrationRequest(profileName));
        result.StatusCode.Should().Be(HttpStatusCode.OK);

        var accessToken = result.Ok();
        accessToken.Should().NotBeNull();

        return await CreateUserInstance(accessToken);
    }

    protected async Task<UserClient> LoginAsync(string email, string password)
    {
        var response = await AuthClient.Auth.PostLoginAsync(new LoginRequest(email, password));
        response
            .IsSuccessStatusCode.Should()
            .BeTrue($"Login failed with {response.StatusCode}: {response.RawContent}");

        var accessToken = response.Ok();
        accessToken.Should().NotBeNull();

        return await CreateUserInstance(accessToken);
    }

    protected async Task DeleteAccountsAsync(params string[] profileNames)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Identity>>();
        var userIds = await db
            .Accounts.Where(x => profileNames.Contains(x.Nickname!))
            .Select(x => x.Id)
            .ToListAsync();

        var ownedGuilds = await db.Guilds.Where(x => userIds.Contains(x.OwnerId)).ToListAsync();
        db.Guilds.RemoveRange(ownedGuilds);
        await db.SaveChangesAsync();

        foreach (var userId in userIds)
        {
            var identity = await userManager.FindByIdAsync(userId.ToString());
            if (identity is not null)
            {
                var result = await userManager.DeleteAsync(identity);
                result
                    .Succeeded.Should()
                    .BeTrue(string.Join(", ", result.Errors.Select(x => x.Description)));
            }
        }
    }

    public void Dispose()
    {
        foreach (var user in Users)
            user.Dispose();
        AuthClient.Dispose();
    }
}
