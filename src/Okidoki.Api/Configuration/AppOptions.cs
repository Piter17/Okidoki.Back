namespace Okidoki.Api.Configuration;

public class AppOptions : ConfigBase<AppOptions>, IConfigSection
{
    public static string SectionName => "AppConfig";

    public int InstanceId { get; init; } = 0;
    public SnowflakeMode SnowflakeMode { get; init; } = SnowflakeMode.Long;
    public bool JsonLongAsString { get; init; } = false;
    public AnonymousRegister AnonymousRegisterPolicy { get; init; } = AnonymousRegister.Deny;
    public bool RequireSharedAuthentication { get; init; }
    [Range(1, int.MaxValue)]
    public int? ImageReadUrlLifetimeSeconds { get; init; }

    public IEnumerable<ValidationResult> Validate(IConfiguration configuration)
    {
        var provider = configuration.GetValue((ImageStorageOptions x) => x.Provider);
        if (provider == ImageStorageProvider.R2 && ImageReadUrlLifetimeSeconds > 604800)
            yield return new ValidationResult(
                "AppConfig:ImageReadUrlLifetimeSeconds must not exceed 604800 for R2.",
                [nameof(ImageReadUrlLifetimeSeconds)]);
    }

    public TimeSpan GetImageReadLifetime(ImageStorageProvider provider)
    {
        var seconds = ImageReadUrlLifetimeSeconds
            ?? (provider == ImageStorageProvider.R2 ? 604800 : 90 * 24 * 60 * 60);
        return TimeSpan.FromSeconds(seconds);
    }
}

public enum SnowflakeMode
{
    Long,
    String
}