using System.Security.Claims;
using Amazon.Runtime;
using Amazon.S3;
using IdGen.DependencyInjection;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;
using Okidoki.Api.Hubs;
using Okidoki.Api.Authorization;
using Okidoki.Api.Services;
using Okidoki.App.Infrastructure.Audit;
using Okidoki.App.Infrastructure.Queries.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.Audit;
using Okidoki.Infrastructure.Data;
using Okidoki.Infrastructure.RealTime;
using Okidoki.Infrastructure.Repositories;
using Okidoki.Infrastructure.Security;
using Okidoki.Infrastructure.Storage;
using Okidoki.Kafka;
using Okidoki.Kafka.Outbox;
using Okidoki.Redis;
using StackExchange.Redis;

namespace Okidoki.Api.Initialization;

public static class AppInitializationExtensions
{
    private const string AuditS3ServiceKey = "AuditS3";

    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services.BindConfig<IdentityOptions>("Identity");
        services.BindConfig<AppOptions>();
        services.BindConfig<AuditOptions>();
        if (configuration.HasSection<AuditS3Options>())
        {
            services.BindConfig<AuditS3Options>();
            services.AddKeyedSingleton<IAmazonS3>(
                AuditS3ServiceKey,
                (sp, _) =>
                {
                    var options = sp.GetRequiredService<IOptions<AuditS3Options>>().Value;
                    return new AmazonS3Client(
                        new BasicAWSCredentials(
                            options.AccessKeyId!,
                            options.SecretAccessKey!
                        ),
                        new AmazonS3Config
                        {
                            ServiceURL = options.ServiceUrl,
                            AuthenticationRegion = options.AuthenticationRegion,
                            ForcePathStyle = true,
                        }
                    );
                }
            );
            services.AddSingleton<IAuditLogReader>(sp =>
                new S3AuditLogStore(
                    sp.GetRequiredKeyedService<IAmazonS3>(AuditS3ServiceKey),
                    sp.GetRequiredService<IOptions<AuditS3Options>>(),
                    sp.GetRequiredService<IOptions<AuditOptions>>()
                )
            );
        }
        else
        {
            services.AddSingleton<IAuditLogReader, MissingAuditLogReader>();
        }
        services.BindConfig<ImageStorageOptions>();
        services.BindConfig<GuildAuthorizationRedis>();
        services.BindConfig<SimulatedLatencyOptions>();
        services.Configure<RedisUserPresenceOptions>(
            configuration.GetSection("RedisPresence"));

        var instanceId = configuration.GetValue((AppOptions x) => x.InstanceId);

        var connectionString = configuration.GetConnectionString("AppDb")
            ?? throw new InvalidOperationException("ConnectionStrings:AppDb must be configured.");

        var sqlConnectionString = new SqlConnectionStringBuilder(connectionString)
        {
            MultipleActiveResultSets = true,
        }.ConnectionString;

        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(sqlConnectionString));

        services.AddIdGen(instanceId);

        services
            .AddIdentityCore<Identity>()
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddApiEndpoints();

        AddDataProtection(services, configuration);
        services.AddAuthentication().ConfigureBearerToken();
        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddAuthenticationSchemes(IdentityConstants.BearerScheme)
                .Build();
            options.FallbackPolicy = options.DefaultPolicy;
            options.AddPolicy(
                SystemAuthorizationPolicies.Administrator,
                policy =>
                {
                    policy.AddAuthenticationSchemes(IdentityConstants.BearerScheme);
                    policy.RequireAuthenticatedUser();
                    policy.AddRequirements(new SystemAdministratorRequirement());
                }
            );
        });
        services.AddScoped<IAuthorizationHandler, SystemAdministratorAuthorizationHandler>();

        typeof(AuthCommandHandler)
            .Assembly.GetTypes()
            .Where(x => x.IsClass && x.CustomAttributes.Any(x => x is IEvent));

        services.AddLiteBus(liteBus =>
        {
            var applicationAssembly = typeof(GetMessagesQuery).Assembly;

            liteBus.AddMessaging(c =>
                c.RegisterFromAssembly(applicationAssembly)
                    .RegisterFromAssembly(typeof(AuthCommandHandler).Assembly)
                    .AddAuditing(audit =>
                        audit
                            .UseTrail<AuditLogTrail>()
                            .UseActorResolver<UserContextAuditActorResolver>()
                            .ForCommands()
                    )
                    // Every command must declare an audit action or an explicit exemption.
                    .RequireDeclaration<AuditDeclaration, ICommand>()
                    .RequireUniqueAuditActions()
            );
            liteBus.AddCommands(c =>
            {
                c.RegisterFromAssembly(applicationAssembly)
                    .RegisterFromAssembly(typeof(AuthCommandHandler).Assembly)
                    .UseUnitOfWork<UnitOfWork>();
            });
            liteBus.AddQueries(q =>
                q.RegisterFromAssembly(applicationAssembly).UseUnitOfWork<UnitOfWork>()
            );
            liteBus.AddEvents(e => e.RegisterFromAssembly(applicationAssembly));
        });

        services.AddHttpContextAccessor();
        services.AddSingleton<HubUserContextAccessor>();
        services.AddScoped<UserContext>();
        services.AddScoped<IUserContext>(sp =>
        {
            // LiteBus uses a separate dispatch scope; share the current request's user context.
            var requestServices =
                sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.RequestServices;
            var fallback = (requestServices ?? sp).GetRequiredService<UserContext>();
            return new HubAwareUserContext(
                sp.GetRequiredService<HubUserContextAccessor>(),
                fallback
            );
        });
        services.AddSingleton<IEmailSender<Identity>, NoOpEmailSender>();
        services.AddImageStorage(configuration);
        services.AddSingleton<ISecureStringGenerator, SecureStringGenerator>();
        services.AddSingleton(_ => Random.Shared);

        services.AddScoped(sp =>
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User ?? new ClaimsPrincipal()
        );

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IGuildRepository, GuildRepository>();
        services.AddScoped<IGuildRoleRepository, GuildRoleRepository>();
        services.AddScoped<IGuildInvitationRepository, GuildInvitationRepository>();
        services.AddScoped<IGuildMutationTransaction, GuildMutationTransaction>();
        services.AddScoped<IFriendRepository, FriendRepository>();
        services.AddScoped<IFriendPairTransaction, FriendPairTransaction>();
        services.AddScoped<IFriendRequestService, FriendRequestService>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddSingleton<IAuditEnvironment, ConfiguredAuditEnvironment>();
        services.AddScoped<IAuditLogWriter, SqlAuditLogWriter>();
        services.AddSingleton<GuildAuthorizationMetrics>();
        services.AddScoped<GuildAuthorizationOutboxMonitor>();
        services.AddHostedService<GuildAuthorizationOutboxMonitorWorker>();

        var redisPublisherEnabled = configuration.GetValue(
            (GuildAuthorizationRedis x) => x.Enabled
        );
        var redisAuthorizationEnabled = configuration.GetValue(
            (GuildAuthorizationRedis x) => x.AuthorizationEnabled
        );
        var redisConnectionString = configuration.GetConnectionString("Redis");
        var requireRealtime = configuration.GetValue<bool>(
            "AppConfig:RequireRealtimeServices");
        if (requireRealtime && string.IsNullOrWhiteSpace(redisConnectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Redis must be configured for real-time presence.");
        }

        var useRedis = !string.IsNullOrWhiteSpace(redisConnectionString)
            || redisPublisherEnabled
            || redisAuthorizationEnabled;
        if (useRedis)
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                if (string.IsNullOrWhiteSpace(redisConnectionString))
                    throw new InvalidOperationException(
                        "ConnectionStrings:Redis must be configured.");
                var redisOptions = ConfigurationOptions.Parse(redisConnectionString);
                redisOptions.AbortOnConnectFail = false;
                return ConnectionMultiplexer.Connect(redisOptions);
            });
            services.AddSingleton<RedisUserPresence>(sp => new(
                sp.GetRequiredService<IConnectionMultiplexer>(),
                sp.GetRequiredService<IOptions<GuildAuthorizationRedis>>().Value.KeyPrefix,
                instanceId,
                sp.GetRequiredService<IOptions<RedisUserPresenceOptions>>().Value));
            services.AddSingleton<IUserPresence>(sp =>
                sp.GetRequiredService<RedisUserPresence>());
        }
        var disableRealtimeWorkers = configuration.GetValue<bool>(
            "AppConfig:DisableRealtimeWorkers");
        if (useRedis && !disableRealtimeWorkers)
            services.AddHostedService<RedisPresenceWorker>();

        if (redisPublisherEnabled || redisAuthorizationEnabled)
        {
            services.AddSingleton(sp => new RedisGuildAuthorizationStore(
                sp.GetRequiredService<IConnectionMultiplexer>(),
                sp.GetRequiredService<IOptions<GuildAuthorizationRedis>>().Value.KeyPrefix
            ));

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
            services.AddScoped<IGuildAuthorizationDataSource>(sp =>
                sp.GetRequiredService<SqlGuildAuthorizationDataSource>()
            );
        }
        services.AddScoped<IGuildAuthorizationService>(sp => new GuildAuthorizationService(
            sp.GetRequiredService<SqlGuildAuthorizationDataSource>(),
            sp.GetRequiredService<IGuildAuthorizationDataSource>()
        ));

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
        var kafkaSection = configuration.GetSection("Kafka");
        if (requireRealtime && !kafkaSection.Exists())
        {
            throw new InvalidOperationException(
                "Kafka must be configured for multi-instance real-time delivery.");
        }
        if (kafkaSection.Exists())
        {
            var kafka = kafkaSection.Get<KafkaProducerOptions>()
                ?? throw new InvalidOperationException("Kafka must be configured.");
            services.AddSingleton(kafka);
            var kafkaConsumer = new KafkaConsumerOptions
            {
                BootstrapServers = kafka.BootstrapServers,
                Topic = kafka.Topic,
                ClientId = configuration["Kafka:ConsumerClientId"]
                    ?? "okidoki-realtime-consumer",
                GroupIdPrefix = configuration["Kafka:GroupIdPrefix"]
                    ?? KafkaConsumerOptions.DefaultGroupIdPrefix,
                InstanceId = instanceId,
            };
            _ = kafkaConsumer.GetGroupId();
            services.AddSingleton(kafkaConsumer);
            services.AddSingleton<IRealTimeEnvelopeProducer, KafkaRealTimeProducer>();
            services.AddScoped<IRealTimeNotifier, KafkaRealTimeNotifier>();
            services.AddSingleton(new KafkaSqlOutboxProcessorOptions());
            services.AddSingleton<SignalRRealTimeDispatcher>();
            if (!disableRealtimeWorkers)
            {
                services.AddHostedService<KafkaTopicInitializer>();
                services.AddHostedService<KafkaRealTimeConsumerWorker>();
                services.AddHostedService<KafkaOutboxWorker>();
            }
        }
        services.AddScoped<IRealTimeRecipientSource, SqlRealTimeRecipientSource>();

        return services;
    }

    private static void AddDataProtection(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        var applicationName =
            configuration["Authentication:DataProtection:ApplicationName"];
        var keyRingPath = configuration["Authentication:DataProtection:KeyRingPath"];
        var hasApplicationName = !string.IsNullOrWhiteSpace(applicationName);
        var hasKeyRingPath = !string.IsNullOrWhiteSpace(keyRingPath);
        var requireShared = configuration.GetValue<bool>(
            "AppConfig:RequireSharedAuthentication"
        );

        if (hasApplicationName != hasKeyRingPath)
        {
            throw new InvalidOperationException(
                "Authentication:DataProtection requires both ApplicationName and KeyRingPath."
            );
        }
        if (requireShared && !hasApplicationName)
        {
            throw new InvalidOperationException(
                "AppConfig:RequireSharedAuthentication requires shared Data Protection configuration."
            );
        }

        if (!hasApplicationName)
        {
            return;
        }
        if (!Path.IsPathRooted(keyRingPath))
        {
            throw new InvalidOperationException(
                "Authentication:DataProtection:KeyRingPath must be an absolute shared path."
            );
        }

        services
            .AddDataProtection()
            .SetApplicationName(applicationName!)
            .PersistKeysToFileSystem(new DirectoryInfo(keyRingPath!));
    }

    private static void AddImageStorage(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var provider = configuration.GetValue((ImageStorageOptions x) => x.Provider);
        if (provider == ImageStorageProvider.Azure)
        {
            var connectionString = configuration.GetConnectionString("BlobStorage")
                ?? throw new InvalidOperationException(
                    "ConnectionStrings:BlobStorage must be configured."
                );
            services.AddAzureClients(x => x.AddBlobServiceClient(connectionString));
            services.AddScoped<IImageStorageService, AzureBlobImageStorageService>();
            services.AddSingleton<IImageStorageSecureService, ImageStorageSecureService>();
            return;
        }

        if (provider != ImageStorageProvider.R2)
            throw new InvalidOperationException("ImageStorage:Provider must be Azure or R2.");

        services.BindConfig<R2StorageOptions>(options =>
            options.ErrorOnUnknownConfiguration = true
        );
        services.AddSingleton<IAmazonS3>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<R2StorageOptions>>().Value;
            return new AmazonS3Client(
                new BasicAWSCredentials(options.AccessKeyId!, options.SecretAccessKey!),
                new AmazonS3Config
                {
                    ServiceURL = options.GetEndpoint().ToString(),
                    AuthenticationRegion = "auto",
                    ForcePathStyle = true,
                }
            );
        });
        services.AddSingleton<R2ImageStorageService>();
        services.AddSingleton<IImageStorageService>(sp =>
            sp.GetRequiredService<R2ImageStorageService>()
        );
        services.AddSingleton<IImageStorageSecureService>(sp =>
            sp.GetRequiredService<R2ImageStorageService>()
        );
    }
}
