using Amazon.Runtime;
using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Audit.Publisher;
using Okidoki.Infrastructure.Audit;
using Okidoki.Infrastructure.Data;

var builder = Host.CreateApplicationBuilder(args);
var queryOnly = args.FirstOrDefault() == "query";
var initializeBucketOnly = args.FirstOrDefault() == "init-bucket";

builder
    .Services.AddOptions<AuditOptions>()
    .BindConfiguration(AuditOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<AuditS3Options>()
    .BindConfiguration(AuditS3Options.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IAmazonS3>(sp =>
{
    var options = sp.GetRequiredService<IOptions<AuditS3Options>>().Value;
    return new AmazonS3Client(
        new BasicAWSCredentials(options.AccessKeyId, options.SecretAccessKey),
        new AmazonS3Config
        {
            ServiceURL = options.ServiceUrl,
            AuthenticationRegion = options.AuthenticationRegion,
            ForcePathStyle = true,
        }
    );
});
builder.Services.AddSingleton<S3AuditLogStore>();
builder.Services.AddSingleton<IAuditLogPublisher>(sp => sp.GetRequiredService<S3AuditLogStore>());
builder.Services.AddSingleton<IAuditLogReader>(sp => sp.GetRequiredService<S3AuditLogStore>());
builder.Services.AddSingleton<IAuditRetentionManager>(sp =>
    sp.GetRequiredService<S3AuditLogStore>()
);
if (!queryOnly && !initializeBucketOnly)
{
    builder
        .Services.AddOptions<AuditPublisherOptions>()
        .BindConfiguration(AuditPublisherOptions.SectionName)
        .ValidateDataAnnotations()
        .ValidateOnStart();
    var connectionString = builder.Configuration.GetConnectionString("AppDb")
        ?? throw new InvalidOperationException("ConnectionStrings:AppDb must be configured.");
    builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
    builder.Services.AddSingleton<IAuditEnvironment, WorkerAuditEnvironment>();
    builder.Services.AddSingleton<AuditPublisherMetrics>();
    builder.Services.AddScoped<AuditOutboxProcessor>();
    builder.Services.AddHostedService<AuditPublisherInitializer>();
    builder.Services.AddHostedService<AuditOutboxWorker>();
}

var host = builder.Build();
if (queryOnly)
{
    var reader = host.Services.GetRequiredService<IAuditLogReader>();
    await AuditArchiveQueryCommand.RunAsync(args, reader, Console.Out);
    return;
}

if (initializeBucketOnly)
{
    await AuditBucket.EnsureAsync(
        host.Services.GetRequiredService<IAmazonS3>(),
        host.Services.GetRequiredService<IOptions<AuditS3Options>>().Value,
        createIfMissing: true,
        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AuditBucketInitializer"),
        CancellationToken.None
    );
    return;
}

await host.RunAsync();
