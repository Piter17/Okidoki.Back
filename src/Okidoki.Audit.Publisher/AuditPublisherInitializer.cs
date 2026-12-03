using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Audit.Publisher;

public sealed class AuditPublisherInitializer(
    IServiceScopeFactory scopeFactory,
    IAmazonS3 client,
    IAuditRetentionManager retention,
    IOptions<AuditS3Options> storage,
    IOptions<AuditOptions> audit,
    ILogger<AuditPublisherInitializer> logger
) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var auditOptions = audit.Value;
        var storageOptions = storage.Value;
        if (string.IsNullOrWhiteSpace(auditOptions.Environment))
            throw new OptionsValidationException(
                AuditOptions.SectionName,
                typeof(AuditOptions),
                ["Audit:Environment must be configured."]
            );
        if (string.IsNullOrWhiteSpace(auditOptions.Region))
            throw new OptionsValidationException(
                AuditOptions.SectionName,
                typeof(AuditOptions),
                ["Audit:Region must be configured."]
            );

        await AuditBucket.EnsureAsync(
            client,
            storageOptions,
            storageOptions.CreateBucketIfMissing,
            logger,
            cancellationToken
        );

        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await context.Database.CanConnectAsync(cancellationToken))
            throw new InvalidOperationException("Audit publisher cannot connect to AppDb.");
        await context.AuditOutbox.AsNoTracking().AnyAsync(cancellationToken);

        await retention.EnsureRetentionAsync(cancellationToken);
        logger.LogInformation(
            "Audit publisher is ready for environment {Environment}, region {Region}, bucket {BucketName}, and retention {RetentionDays} days.",
            auditOptions.Environment,
            auditOptions.Region,
            storageOptions.BucketName,
            storageOptions.RetentionDays
        );
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public static class AuditBucket
{
    public static async Task EnsureAsync(
        IAmazonS3 client,
        AuditS3Options options,
        bool createIfMissing,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await client.HeadBucketAsync(
                new HeadBucketRequest { BucketName = options.BucketName },
                cancellationToken
            );
        }
        catch (AmazonS3Exception exception) when (
            createIfMissing
            && exception.StatusCode == System.Net.HttpStatusCode.NotFound
        )
        {
            logger.LogInformation(
                "Audit bucket {BucketName} is missing; creating it because bucket creation is enabled.",
                options.BucketName
            );
            await client.PutBucketAsync(
                new PutBucketRequest { BucketName = options.BucketName },
                cancellationToken
            );
        }
    }
}
