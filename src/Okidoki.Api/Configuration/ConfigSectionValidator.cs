using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Okidoki.Api.Configuration;

internal sealed class ConfigSectionValidator<T>(IConfiguration configuration) : IValidateOptions<T>
    where T : class, IConfigSection
{
    public ValidateOptionsResult Validate(string? name, T options)
    {
        var failures = options.Validate(configuration)
            .Select(result => result.ErrorMessage ?? $"Invalid configuration in {T.SectionName}.")
            .ToArray();
        return failures.Length == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
