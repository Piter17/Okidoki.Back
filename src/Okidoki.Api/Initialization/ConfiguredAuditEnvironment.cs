using Microsoft.Extensions.Options;
using Okidoki.Api.Configuration;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;

namespace Okidoki.Api.Initialization;

public sealed class ConfiguredAuditEnvironment(
    IOptions<AuditOptions> audit,
    IOptions<AppOptions> app
) : IAuditEnvironment
{
    public string Environment => audit.Value.Environment;
    public string Region => audit.Value.Region;
    public int InstanceId => app.Value.InstanceId;
}
