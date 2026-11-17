using IdGen.DependencyInjection;
using LiteBus.Commands;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Azure;
using Okidoki.Api.Hubs;
using Okidoki.App.Infrastructure.Queries.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using Okidoki.Infrastructure.RealTime;
using Okidoki.Infrastructure.Repositories;
using Okidoki.Infrastructure.Security;
using Okidoki.Infrastructure.Storage;
using Okidoki.Redis;
using StackExchange.Redis;
using System.Security.Claims;

namespace Okidoki.Api.Initialization;

public static class AppInitializationExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.BindConfig<IdentityOptions>("Identity");
        services.BindConfig<AppOptions>();
        services.BindConfig<SimulatedLatencyOptions>();

        var instanceId = configuration.GetValue((AppOptions x) => x.InstanceId);

        var connectionString = configuration.GetConnectionString("AppDb")
            ?? throw new InvalidOperationException("ConnectionStrings:AppDb must be configured.");

        var storageConnectionString = configuration.GetConnectionString("BlobStorage")
            ?? throw new InvalidOperationException("ConnectionStrings:BlobStorage must be configured.");

        var sqlConnectionString = new SqlConnectionStringBuilder(connectionString)
        {
            MultipleActiveResultSets = true,
        }.ConnectionString;

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(sqlConnectionString));

        services.AddIdGen(instanceId);

        services.AddIdentityCore<Identity>()
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddApiEndpoints();

        services.AddAuthentication().ConfigureBearerToken();
        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddAuthenticationSchemes(IdentityConstants.BearerScheme)
                .Build();
            options.FallbackPolicy = options.DefaultPolicy;
        });

        services.AddLiteBus(liteBus =>
        {
            var applicationAssembly = typeof(GetMessagesQuery).Assembly;

            // liteBus.AddMessaging(_ => { });
            liteBus.AddMessaging(c => c.RegisterFromAssembly(applicationAssembly));
            liteBus.AddCommands(c => c.RegisterFromAssembly(applicationAssembly));
            liteBus.AddQueries(q => q.RegisterFromAssembly(applicationAssembly));
            liteBus.AddEvents(e => e.RegisterFromAssembly(applicationAssembly));
        });

        services.AddHttpContextAccessor();
        services.AddScoped<UserContext>();
        services.AddScoped<IUserContext>(sp =>
        {
            // LiteBus uses a separate dispatch scope; share the current request's user context.
            var requestServices = sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.RequestServices;
            return (requestServices ?? sp).GetRequiredService<UserContext>();
        });
        services.AddSingleton<IEmailSender<Identity>, NoOpEmailSender>();
        services.AddAzureClients(x => x.AddBlobServiceClient(storageConnectionString));
        services.AddScoped<IImageStorageService, AzureBlobImageStorageService>();
        services.AddSingleton<IImageStorageSecureService, ImageStorageSecureService>();
        services.AddSingleton<ISecureStringGenerator, SecureStringGenerator>();
        services.AddSingleton<Random>(_ => Random.Shared);

        services.AddScoped(sp =>
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User
            ?? new ClaimsPrincipal());

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IGuildRepository, GuildRepository>();
        services.AddScoped<IFriendRepository, FriendRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();

        if (configuration.GetValue<bool>("GuildAuthorizationRedis:Enabled"))
        {
            var redisConnection = configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis must be configured.");
            var keyPrefix = configuration["GuildAuthorizationRedis:KeyPrefix"];
            if (string.IsNullOrWhiteSpace(keyPrefix))
                throw new InvalidOperationException("GuildAuthorizationRedis:KeyPrefix must be configured.");

            var redisOptions = ConfigurationOptions.Parse(redisConnection);
            redisOptions.AbortOnConnectFail = false;
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisOptions));
            services.AddSingleton(sp => new RedisGuildAuthorizationStore(
                sp.GetRequiredService<IConnectionMultiplexer>(), keyPrefix));
            services.AddScoped<GuildAuthorizationOutboxProcessor>();
            services.AddHostedService<GuildAuthorizationOutboxWorker>();
        }

        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IFriendService, FriendService>();
        services.AddScoped<IGuildAuthorizationService, GuildAuthorizationService>();
        services.AddScoped<IGuildService, GuildService>();
        services.AddScoped<IChatService, ChatService>();

        services.AddSignalR(options =>
        {
            // options.KeepAliveInterval = TimeSpan.FromSeconds(10);
            // options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IRealTimeNotifier, SignalRRealTimeNotifier>();
        services.AddScoped<ICacheLoader, CacheLoader>();
        services.AddSingleton<IUserPresence, InMemoryUserPresence>();
        services.AddSingleton<IOnlineCache, OnlineCache>();

        return services;
    }
}
