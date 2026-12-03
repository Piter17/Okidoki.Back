extern alias auditpublisher;
using System.Reflection;

using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Okidoki.Api.Tests.Tests.Component.Audit;
using Okidoki.App.Configuration;
using Okidoki.Infrastructure.Audit;
using AuditPublisherInitializer = auditpublisher::Okidoki.Audit.Publisher.AuditPublisherInitializer;

namespace Okidoki.Api.Tests.Tests.Integration.Audit;

[Collection(SqlIntegrationCollection.Name)]
public sealed class AuditPublisherInitializerTests(
    ApiWebApplicationFactory factory,
    ITestOutputHelper output
) : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task StartupChecksBucketSqlAndLifecycleBeforeWorkerCanClaim()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        var store = CreateStore(client);
        var initializer = CreateInitializer(client, store);

        await initializer.StartAsync(TestContext.Current.CancellationToken);

        proxy.HeadBucketCalled.Should().BeTrue();
        proxy.LifecycleRequest.Should().NotBeNull();
        proxy
            .LifecycleRequest!.Configuration.Rules.Should()
            .ContainSingle()
            .Which.Filter.LifecycleFilterPredicate.Should()
            .BeOfType<LifecyclePrefixPredicate>()
            .Which.Prefix.Should()
            .Be("audit/development/local/");
    }

    [Fact]
    public async Task UnavailableBucketStopsStartupBeforeLifecycleOrClaim()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        proxy.ThrowOnHeadBucket = true;
        var initializer = CreateInitializer(client, CreateStore(client));

        await initializer
            .Invoking(x => x.StartAsync(TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<AmazonS3Exception>()
            .WithMessage("Bucket is unavailable.");

        proxy.HeadBucketCalled.Should().BeTrue();
        proxy.LifecycleRequest.Should().BeNull();
    }

    [Fact]
    public async Task MissingDevelopmentBucketIsCreatedWhenExplicitlyEnabled()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        proxy.MissingBucketOnHeadBucket = true;
        var initializer = CreateInitializer(client, CreateStore(client), createBucketIfMissing: true);

        await initializer.StartAsync(TestContext.Current.CancellationToken);

        proxy.PutBucketCalled.Should().BeTrue();
        proxy.LifecycleRequest.Should().NotBeNull();
    }

    private AuditPublisherInitializer CreateInitializer(
        IAmazonS3 client,
        S3AuditLogStore store,
        bool createBucketIfMissing = false
    ) =>
        new(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            client,
            store,
            Options.Create(
                new AuditS3Options
                {
                    ServiceUrl = "https://audit.example.test",
                    BucketName = "audit-bucket",
                    AccessKeyId = "access",
                    SecretAccessKey = "secret",
                    RetentionDays = 90,
                    CreateBucketIfMissing = createBucketIfMissing,
                }
            ),
            Options.Create(new AuditOptions { Environment = "development", Region = "local" }),
            NullLogger<AuditPublisherInitializer>.Instance
        );

    private static S3AuditLogStore CreateStore(IAmazonS3 client) =>
        new(
            client,
            Options.Create(
                new AuditS3Options
                {
                    ServiceUrl = "https://audit.example.test",
                    BucketName = "audit-bucket",
                    AccessKeyId = "access",
                    SecretAccessKey = "secret",
                    RetentionDays = 90,
                }
            ),
            Options.Create(new AuditOptions { Environment = "development", Region = "local" })
        );
}
