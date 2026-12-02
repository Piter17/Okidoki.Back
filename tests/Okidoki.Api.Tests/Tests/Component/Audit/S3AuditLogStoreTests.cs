using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Audit;

namespace Okidoki.Api.Tests.Tests.Component.Audit;

public sealed class S3AuditLogStoreTests
{
    [Fact]
    public async Task PublishesCompressedAuditBatchAndQueriesItBack()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        var store = CreateStore(client);
        var batch = new AuditLogBatch
        {
            BatchId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            Environment = "production",
            Region = "eu-west",
            FromUtc = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc),
            ToUtc = new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc),
            Events =
            [
                new AuditEventEnvelope
                {
                    Environment = "production",
                    Region = "eu-west",
                    InstanceId = 11,
                    Entry = new AuditLogEntry
                    {
                        Id = 1234,
                        Action = "guild.member.kick",
                        Outcome = AuditLogOutcome.Denied,
                        ActorId = "42",
                        TargetKind = "guild-member",
                        TargetId = "10:42",
                        MessageType = "KickUserCommand",
                        OccurredAtUtc = new DateTime(2026, 11, 30, 21, 1, 0, DateTimeKind.Utc),
                    },
                },
            ],
        };

        await store.PublishAsync(batch, TestContext.Current.CancellationToken);
        proxy
            .PutObjectKeys.Should()
            .ContainSingle()
            .Which.Should()
            .Be(
                "audit/production/eu-west/year=2026/month=11/day=30/hour=21/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee.jsonl.gz"
            );
        proxy.StoredObjects.Single().Value.Should().NotBeEmpty().And.StartWith([0x1f, 0x8b]);

        var entries = await store.QueryAsync(
            new AuditLogQuery
            {
                ActorId = "42",
                Action = "guild.member.kick",
                FromUtc = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc),
            },
            TestContext.Current.CancellationToken
        );

        entries.Should().ContainSingle();
        entries[0].Id.Should().Be(1234);
        entries[0].Outcome.Should().Be(AuditLogOutcome.Denied);
    }

    [Fact]
    public async Task ConfiguresNinetyDayLifecycleForOnlyTheRegionalPrefix()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        var store = CreateStore(client);

        await store.EnsureRetentionAsync(TestContext.Current.CancellationToken);

        proxy.LifecycleRequest.Should().NotBeNull();
        proxy.LifecycleRequest!.BucketName.Should().Be("audit-bucket");
        var rule = proxy.LifecycleRequest.Configuration.Rules.Should().ContainSingle().Subject;
        rule.Status.Should().Be(LifecycleRuleStatus.Enabled);
        rule.Expiration.Days.Should().Be(90);
        rule.NoncurrentVersionExpiration.NoncurrentDays.Should().Be(90);
        rule.Filter.LifecycleFilterPredicate.Should()
            .BeOfType<LifecyclePrefixPredicate>()
            .Which.Prefix.Should()
            .Be("audit/production/eu-west/");
    }

    [Fact]
    public async Task PublishingUsesBatchIdentityInsteadOfRepeatingStartupConfigurationCheck()
    {
        var client = DispatchProxy.Create<IAmazonS3, TestAmazonS3Proxy>();
        var proxy = (TestAmazonS3Proxy)(object)client;
        var store = CreateStore(client);
        var batch = new AuditLogBatch
        {
            BatchId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Environment = "development",
            Region = "us-east",
            FromUtc = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc),
            ToUtc = new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc),
            Events =
            [
                new AuditEventEnvelope
                {
                    Environment = "development",
                    Region = "us-east",
                    InstanceId = 11,
                    Entry = new AuditLogEntry
                    {
                        Id = 9876,
                        Action = "test.action",
                        Outcome = AuditLogOutcome.Succeeded,
                        MessageType = "TestCommand",
                        OccurredAtUtc = new DateTime(2026, 11, 30, 21, 1, 0, DateTimeKind.Utc),
                    },
                },
            ],
        };

        await store.PublishAsync(batch, TestContext.Current.CancellationToken);

        proxy
            .PutObjectKeys.Should()
            .ContainSingle()
            .Which.Should()
            .StartWith("audit/development/us-east/year=2026/month=11/day=30/hour=21/");
    }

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
            Options.Create(new AuditOptions { Environment = "production", Region = "eu-west" })
        );
}

public class TestAmazonS3Proxy : DispatchProxy
{
    public bool ThrowOnHeadBucket { get; set; }
    public bool MissingBucketOnHeadBucket { get; set; }
    public bool HeadBucketCalled { get; private set; }
    public bool PutBucketCalled { get; private set; }
    public List<string> PutObjectKeys { get; } = [];
    public Dictionary<string, byte[]> StoredObjects { get; } = [];
    public PutLifecycleConfigurationRequest? LifecycleRequest { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var request = args?.FirstOrDefault();
        switch (targetMethod?.Name)
        {
            case nameof(IAmazonS3.PutObjectAsync):
            {
                var put = (PutObjectRequest)request!;
                using var content = new MemoryStream();
                put.InputStream.CopyTo(content);
                var bytes = content.ToArray();
                PutObjectKeys.Add(put.Key);
                StoredObjects[put.Key] = bytes;
                return Task.FromResult(new PutObjectResponse());
            }
            case nameof(IAmazonS3.ListObjectsV2Async):
            {
                var response = new ListObjectsV2Response { IsTruncated = false };
                response.S3Objects.AddRange(
                    StoredObjects.Keys.Select(key => new S3Object { Key = key })
                );
                return Task.FromResult(response);
            }
            case nameof(IAmazonS3.GetObjectAsync):
            {
                var get = (GetObjectRequest)request!;
                return Task.FromResult(
                    new GetObjectResponse
                    {
                        ResponseStream = new MemoryStream(StoredObjects[get.Key], writable: false),
                    }
                );
            }
            case nameof(IAmazonS3.PutLifecycleConfigurationAsync):
                LifecycleRequest = (PutLifecycleConfigurationRequest)request!;
                return Task.FromResult(new PutLifecycleConfigurationResponse());
            case nameof(IAmazonS3.HeadBucketAsync):
                HeadBucketCalled = true;
                if (ThrowOnHeadBucket)
                    throw new AmazonS3Exception("Bucket is unavailable.");
                if (MissingBucketOnHeadBucket)
                    throw new AmazonS3Exception(
                        "Bucket is missing.",
                        Amazon.Runtime.ErrorType.Unknown,
                        "NoSuchBucket",
                        "test-request",
                        System.Net.HttpStatusCode.NotFound
                    );
                return Task.FromResult(new HeadBucketResponse());
            case nameof(IAmazonS3.PutBucketAsync):
                PutBucketCalled = true;
                return Task.FromResult(new PutBucketResponse());
            case nameof(IDisposable.Dispose):
                return null;
            default:
                throw new NotSupportedException(
                    $"Method {targetMethod?.Name} is not supported by the S3 test proxy."
                );
        }
    }
}
