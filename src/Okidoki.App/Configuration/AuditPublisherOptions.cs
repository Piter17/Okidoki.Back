using System.ComponentModel.DataAnnotations;

namespace Okidoki.App.Configuration;

public sealed class AuditPublisherOptions : ConfigBase<AuditPublisherOptions>, IConfigSection
{
    public static string SectionName => "Audit:Publisher";

    [Range(1, 1000)]
    public int BatchSize { get; init; } = 200;

    [Range(10, 3600)]
    public int LeaseSeconds { get; init; } = 120;

    [Range(1, 3600)]
    public int IdleDelaySeconds { get; init; } = 5;

    [Range(1, 100)]
    public int MaxAttempts { get; init; } = 10;
}

public sealed class AuditS3Options : ConfigBase<AuditS3Options>, IConfigSection
{
    public static string SectionName => "Audit:S3";

    [Required, Url]
    public string? ServiceUrl { get; init; }

    [Required, RegularExpression(@"^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$")]
    public string? BucketName { get; init; }

    [Required]
    public string? AccessKeyId { get; init; }

    [Required]
    public string? SecretAccessKey { get; init; }

    public string AuthenticationRegion { get; init; } = "auto";

    [Range(1, 36500)]
    public int RetentionDays { get; init; } = 90;

    public bool CreateBucketIfMissing { get; init; }
}
