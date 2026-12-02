using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Client.Api;
using Okidoki.Client.Client;
using Okidoki.Client.Extensions;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class ApiClientSession : IDisposable
{
    private readonly ServiceProvider services;

    private ApiClientSession(ServiceProvider services)
    {
        this.services = services;
    }

    public IAuthApi Auth { get; private set; } = null!;
    public IChannelApi Channels { get; private set; } = null!;
    public IFriendsApi Friends { get; private set; } = null!;
    public IGuildsApi Guilds { get; private set; } = null!;
    public IUserApi Users { get; private set; } = null!;
    public IUserProfileApi Profiles { get; private set; } = null!;

    public static ApiClientSession Create(
        WebApplicationFactory<Program> factory,
        string accessToken = "test-token",
        Action<IHttpClientBuilder>? configureHttpClient = null
    ) =>
        Create(
            factory.Server.BaseAddress,
            () => factory.Server.CreateHandler(),
            accessToken,
            configureHttpClient
        );

    public static ApiClientSession Create(
        Uri baseAddress,
        Func<HttpMessageHandler> handlerFactory,
        string accessToken = "test-token",
        Action<IHttpClientBuilder>? configureHttpClient = null
    )
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(options =>
        {
            options.AddTokens(new BearerToken(accessToken));
            options.UseProvider<RateLimitProvider<BearerToken>, BearerToken>();
            options.AddApiHttpClients(
                client => client.BaseAddress = baseAddress,
                builder =>
                {
                    builder.ConfigurePrimaryHttpMessageHandler(handlerFactory);
                    configureHttpClient?.Invoke(builder);
                }
            );
        });

        var provider = services.BuildServiceProvider();
        return new ApiClientSession(provider)
        {
            Auth = provider.GetRequiredService<IAuthApi>(),
            Channels = provider.GetRequiredService<IChannelApi>(),
            Friends = provider.GetRequiredService<IFriendsApi>(),
            Guilds = provider.GetRequiredService<IGuildsApi>(),
            Users = provider.GetRequiredService<IUserApi>(),
            Profiles = provider.GetRequiredService<IUserProfileApi>(),
        };
    }

    public void Dispose() => services.Dispose();
}
