using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Infrastructure.Audit;

public sealed class S3AuditLogStore(
    IAmazonS3 client,
    IOptions<AuditS3Options> storage,
    IOptions<AuditOptions> audit
) : IAuditLogPublisher, IAuditLogReader, IAuditRetentionManager
{
    private static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();

    public async Task PublishAsync(
        AuditLogBatch batch,
        CancellationToken cancellationToken = default
    )
    {
        if (batch.Events.Count == 0)
            throw new ArgumentException(
                "An audit batch must contain at least one event.",
                nameof(batch)
            );
        if (
            batch.Events.Any(x =>
                x.Environment != batch.Environment
                || x.Region != batch.Region
                || x.SchemaVersion != AuditEventEnvelope.CurrentSchemaVersion
            )
        )
            throw new InvalidDataException(
                "Audit batch contains events with inconsistent metadata."
            );

        await using var content = new MemoryStream();
        await using (
            var gzip = new GZipStream(content, CompressionLevel.SmallestSize, leaveOpen: true)
        )
        {
            foreach (var auditEvent in batch.Events.OrderBy(x => x.Entry.Id))
            {
                await JsonSerializer.SerializeAsync(
                    gzip,
                    auditEvent,
                    SerializerOptions,
                    cancellationToken
                );
                gzip.WriteByte((byte)'\n');
            }
        }

        content.Position = 0;
        var key = GetObjectKey(batch);
        await client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = storage.Value.BucketName,
                Key = key,
                InputStream = content,
                AutoCloseStream = false,
                AutoResetStreamPosition = false,
                ContentType = "application/x-ndjson",
                Headers = { ContentEncoding = "gzip" },
                DisablePayloadSigning = true,
                DisableDefaultChecksumValidation = true,
                Metadata =
                {
                    ["audit-schema-version"] = AuditEventEnvelope.CurrentSchemaVersion.ToString(
                        CultureInfo.InvariantCulture
                    ),
                    ["audit-entry-count"] = batch.Events.Count.ToString(
                        CultureInfo.InvariantCulture
                    ),
                    ["audit-batch-id"] = batch.BatchId.ToString("D"),
                },
            },
            cancellationToken
        );
    }

    public async Task EnsureRetentionAsync(CancellationToken cancellationToken = default)
    {
        var prefix = GetRegionPrefix();
        await client.PutLifecycleConfigurationAsync(
            new PutLifecycleConfigurationRequest
            {
                BucketName = storage.Value.BucketName,
                Configuration = new LifecycleConfiguration
                {
                    Rules =
                    [
                        new LifecycleRule
                        {
                            Id = "okidoki-audit-expiration",
                            Filter = new LifecycleFilter
                            {
                                LifecycleFilterPredicate = new LifecyclePrefixPredicate
                                {
                                    Prefix = prefix,
                                },
                            },
                            Status = LifecycleRuleStatus.Enabled,
                            Expiration = new LifecycleRuleExpiration
                            {
                                Days = storage.Value.RetentionDays,
                            },
                            NoncurrentVersionExpiration =
                                new LifecycleRuleNoncurrentVersionExpiration
                                {
                                    NoncurrentDays = storage.Value.RetentionDays,
                                },
                            AbortIncompleteMultipartUpload =
                                new LifecycleRuleAbortIncompleteMultipartUpload
                                {
                                    DaysAfterInitiation = 1,
                                },
                        },
                    ],
                },
            },
            cancellationToken
        );
    }

    public async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        AuditLogQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var objects = new List<S3Object>();
        var continuationToken = (string?)null;
        do
        {
            var response = await client.ListObjectsV2Async(
                new ListObjectsV2Request
                {
                    BucketName = storage.Value.BucketName,
                    Prefix = GetRegionPrefix(),
                    ContinuationToken = continuationToken,
                },
                cancellationToken
            );
            objects.AddRange(response.S3Objects);
            continuationToken =
                response.IsTruncated == true ? response.NextContinuationToken : null;
        } while (continuationToken is not null && !cancellationToken.IsCancellationRequested);

        var limit = Math.Clamp(query.Limit, 1, 500);
        var events = new List<AuditLogEntry>();
        foreach (var auditObject in objects.OrderByDescending(x => x.Key))
        {
            using var response = await client.GetObjectAsync(
                new GetObjectRequest
                {
                    BucketName = storage.Value.BucketName,
                    Key = auditObject.Key,
                },
                cancellationToken
            );
            await using var gzip = new GZipStream(
                response.ResponseStream,
                CompressionMode.Decompress
            );
            using var reader = new StreamReader(gzip);
            var objectEvents = new List<AuditLogEntry>();
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                var envelope = JsonSerializer.Deserialize<AuditEventEnvelope>(
                    line,
                    SerializerOptions
                )
                    ?? throw new InvalidDataException(
                        $"Audit object {auditObject.Key} contains an empty event."
                    );
                if (envelope.SchemaVersion != AuditEventEnvelope.CurrentSchemaVersion)
                    throw new InvalidDataException(
                        $"Audit object {auditObject.Key} contains unsupported schema version {envelope.SchemaVersion}."
                    );
                if (
                    envelope.Environment != audit.Value.Environment
                    || envelope.Region != audit.Value.Region
                )
                    throw new InvalidDataException(
                        $"Audit object {auditObject.Key} contains an event for another region or environment."
                    );
                if (Matches(envelope.Entry, query))
                    objectEvents.Add(envelope.Entry);
            }

            events.AddRange(objectEvents.OrderByDescending(x => x.Id));
        }

        return events.DistinctBy(x => x.Id).OrderByDescending(x => x.Id).Take(limit).ToList();
    }

    private string GetRegionPrefix() => $"audit/{audit.Value.Environment}/{audit.Value.Region}/";

    private static string GetObjectKey(AuditLogBatch batch) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"audit/{batch.Environment}/{batch.Region}/year={batch.FromUtc:yyyy}/month={batch.FromUtc:MM}/day={batch.FromUtc:dd}/hour={batch.FromUtc:HH}/{batch.BatchId:D}.jsonl.gz"
        );

    private static bool Matches(AuditLogEntry entry, AuditLogQuery query) =>
        (query.ActorId is null || entry.ActorId == query.ActorId)
        && (query.Action is null || entry.Action == query.Action)
        && (query.TargetKind is null || entry.TargetKind == query.TargetKind)
        && (query.TargetId is null || entry.TargetId == query.TargetId)
        && (query.Outcome is null || entry.Outcome == query.Outcome)
        && (query.FromUtc is null || entry.OccurredAtUtc >= query.FromUtc)
        && (query.ToUtc is null || entry.OccurredAtUtc < query.ToUtc)
        && (query.BeforeId is null || entry.Id < query.BeforeId);

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
