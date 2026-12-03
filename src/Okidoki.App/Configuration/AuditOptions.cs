using System.ComponentModel.DataAnnotations;

namespace Okidoki.App.Configuration;

public sealed class AuditOptions : ConfigBase<AuditOptions>, IConfigSection
{
    public static string SectionName => "Audit";

    [Required, RegularExpression("^[a-z0-9][a-z0-9-]{1,31}$")]
    public string Environment { get; init; } = string.Empty;

    [Required, RegularExpression("^[a-z0-9][a-z0-9-]{1,31}$")]
    public string Region { get; init; } = string.Empty;
}
