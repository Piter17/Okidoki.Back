using IdGen.DependencyInjection;
using Amazon.Runtime;
using Amazon.S3;
using LiteBus.Commands;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;
using Okidoki.Api.Hubs;
using Okidoki.Api.Services;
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
        services.BindConfig<ImageStorageOptions>();
        services.BindConfig<GuildAuthorizationRedis>();
        services.BindConfig<SimulatedLatencyOptions>();

        var instanceId = configuration.GetValue((AppOptions x) => x.InstanceId);

        var connectionString = configuration.GetConnectionString("AppDb")
            ?? throw new InvalidOperationException("ConnectionStrings:AppDb must be configured.");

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
            liteBus.AddCommands(c =>
            {
                c.RegisterFromAssembly(applicationAssembly);
                c.RegisterFromAssembly(typeof(AuthCommandHandler).Assembly);
            });
            liteBus.AddQueries(q => q.RegisterFromAssembly(applicationAssembly));
            liteBus.AddEvents(e => e.RegisterFromAssembly(applicationAssembly));
        });

        services.AddHttpContextAccessor();
        services.AddSingleton<HubUserContextAccessor>();
        services.AddScoped<UserContext>();
        services.AddScoped<IUserContext>(sp =>
        {
            // LiteBus uses a separate dispatch scope; share the current request's user context.
            var requestServices = sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.RequestServices;
            var fallback = (requestServices ?? sp).GetRequiredService<UserContext>();
            return new HubAwareUserContext(sp.GetRequiredService<HubUserContextAccessor>(), fallback);
        });
        services.AddSingleton<IEmailSender<Identity>, NoOpEmailSender>();
        services.AddImageStorage(configuration);
        services.AddSingleton<ISecureStringGenerator, SecureStringGenerator>();
        services.AddSingleton<Random>(_ => Random.Shared);

        services.AddScoped(sp =>
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User
            ?? new ClaimsPrincipal());

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IGuildRepository, GuildRepository>();
        services.AddScoped<IFriendRepository, FriendRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddSingleton<GuildAuthorizationMetrics>();
        services.AddScoped<GuildAuthorizationOutboxMonitor>();
        services.AddHostedService<GuildAuthorizationOutboxMonitorWorker>();

        var redisPublisherEnabled = configuration.GetValue((GuildAuthorizationRedis x) => x.Enabled);
        var redisAuthorizationEnabled = configuration.GetValue((GuildAuthorizationRedis x) => x.AuthorizationEnabled);
        if (redisPublisherEnabled || redisAuthorizationEnabled)
        {
            services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                _ = sp.GetRequiredService<IOptions<GuildAuthorizationRedis>>().Value;
                var redisOptions = ConfigurationOptions.Parse(configuration.GetConnectionString("Redis")!);
                redisOptions.AbortOnConnectFail = false;
                return ConnectionMultiplexer.Connect(redisOptions);
            });
            services.AddSingleton(sp => new RedisGuildAuthorizationStore(
                sp.GetRequiredService<IConnectionMultiplexer>(),
                sp.GetRequiredService<IOptions<GuildAuthorizationRedis>>().Value.KeyPrefix));

            if (redisPublisherEnabled)
            {
                services.AddScoped<GuildAuthorizationOutboxProcessor>();
                services.AddHostedService<GuildAuthorizationOutboxWorker>();
            }
        }

        services.AddScoped<SqlGuildAuthorizationDataSource>();
        if (redisAuthorizationEnabled)
        {
            services.AddScoped<IGuildAuthorizationDataSource, RedisGuildAuthorizationDataSource>();
        }
        else
        {
            services.AddScoped<IGuildAuthorizationDataSource>(sp => sp.GetRequiredService<SqlGuildAuthorizationDataSource>());
        }
        services.AddScoped<IGuildAuthorizationService>(sp => new GuildAuthorizationService(
            sp.GetRequiredService<SqlGuildAuthorizationDataSource>(),
            sp.GetRequiredService<IGuildAuthorizationDataSource>()));

        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<AuthOperations>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IGuildInvitationService, GuildInvitationService>();

        services.AddSignalR(options =>
        {
            options.AddFilter<UserContextHubFilter>();
            // options.KeepAliveInterval = TimeSpan.FromSeconds(10);
            // options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IRealTimeNotifier, SignalRRealTimeNotifier>();
        services.AddScoped<ICacheLoader, CacheLoader>();
        services.AddSingleton<IUserPresence, InMemoryUserPresence>();
        services.AddSingleton<IOnlineCache, OnlineCache>();

        return services;
    }

    private static void AddImageStorage(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration.GetValue((ImageStorageOptions x) => x.Provider);
        if (provider == ImageStorageProvider.Azure)
        {
            var connectionString = configuration.GetConnectionString("BlobStorage")
                ?? throw new InvalidOperationException("ConnectionStrings:BlobStorage must be configured.");
            services.AddAzureClients(x => x.AddBlobServiceClient(connectionString));
            services.AddScoped<IImageStorageService, AzureBlobImageStorageService>();
            services.AddSingleton<IImageStorageSecureService, ImageStorageSecureService>();
            return;
        }

        if (provider != ImageStorageProvider.R2)
            throw new InvalidOperationException("ImageStorage:Provider must be Azure or R2.");

        services.BindConfig<R2StorageOptions>(options => options.ErrorOnUnknownConfiguration = true);
        services.AddSingleton<IAmazonS3>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<R2StorageOptions>>().Value;
            return new AmazonS3Client(new BasicAWSCredentials(options.AccessKeyId!, options.SecretAccessKey!),
                new AmazonS3Config { ServiceURL = options.GetEndpoint().ToString(), AuthenticationRegion = "auto", ForcePathStyle = true });
        });
        services.AddSingleton<R2ImageStorageService>();
        services.AddSingleton<IImageStorageService>(sp => sp.GetRequiredService<R2ImageStorageService>());
        services.AddSingleton<IImageStorageSecureService>(sp => sp.GetRequiredService<R2ImageStorageService>());
    }
}
