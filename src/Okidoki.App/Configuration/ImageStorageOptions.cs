using System.ComponentModel.DataAnnotations;

namespace Okidoki.App.Configuration;

public enum ImageStorageProvider
{
    Azure,
    R2
}

public sealed class ImageStorageOptions : ConfigBase<ImageStorageOptions>, IConfigSection
{
    public static string SectionName => "ImageStorage";

    [EnumDataType(typeof(ImageStorageProvider))]
    public ImageStorageProvider Provider { get; init; } = ImageStorageProvider.Azure;
}

public sealed class R2StorageOptions : ConfigBase<R2StorageOptions>, IConfigSection
{
    public static string SectionName => "ImageStorage:R2";

    [Required, RegularExpression("^[a-fA-F0-9]{32}$")]
    public string? AccountId { get; init; }
    [Required, RegularExpression(@"^(?!.*\.\.)[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$")]
    public string? BucketName { get; init; }
    [Required]
    public string? AccessKeyId { get; init; }
    [Required]
    public string? SecretAccessKey { get; init; }
    public string? CdnEndpoint { get; init; }
    public Uri GetEndpoint() => new($"https://{AccountId}.r2.cloudflarestorage.com/");
}
