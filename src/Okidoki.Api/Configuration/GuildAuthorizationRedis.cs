using Microsoft.Extensions.Configuration;
using System.ComponentModel.DataAnnotations;

namespace Okidoki.Api.Configuration;


public class GuildAuthorizationRedis : ConfigBase<GuildAuthorizationRedis>, IConfigSection
{
    public static string SectionName => "GuildAuthorizationRedis";

    public bool Enabled { get; init; } = false;
    public bool AuthorizationEnabled { get; init; } = false;
    public string KeyPrefix { get; init; } = "okidoki";

    public IEnumerable<ValidationResult> Validate(IConfiguration configuration)
    {
        if (AuthorizationEnabled && !Enabled)
            yield return new ValidationResult(
                "GuildAuthorizationRedis:Enabled must be true when Redis authorization is enabled.",
                [nameof(Enabled), nameof(AuthorizationEnabled)]);

        if (Enabled || AuthorizationEnabled)
        {
            if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Redis")))
                yield return new ValidationResult("ConnectionStrings:Redis must be configured.");
            if (string.IsNullOrWhiteSpace(configuration.GetValue((GuildAuthorizationRedis x) => x.KeyPrefix)))
                yield return new ValidationResult("GuildAuthorizationRedis:KeyPrefix must be configured.", [nameof(KeyPrefix)]);
        }
    }
}
