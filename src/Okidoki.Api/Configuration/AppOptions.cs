namespace Okidoki.Api.Configuration;


public class AppOptions : ConfigBase<AppOptions>, IConfigSection
{
    public static string SectionName => "AppConfig";

    public int InstanceId { get; init; } = 0;
    public bool JsonLongAsString { get; init; } = false;
    public AnonymousRegister AnonymousRegisterPolicy { get; init; } = AnonymousRegister.Deny;
}
