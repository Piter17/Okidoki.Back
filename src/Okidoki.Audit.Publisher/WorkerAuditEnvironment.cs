using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.App.Interfaces.Services;

namespace Okidoki.Audit.Publisher;

public sealed class WorkerAuditEnvironment(IOptions<AuditOptions> options) : IAuditEnvironment
{
    public string Environment => options.Value.Environment;
    public string Region => options.Value.Region;
    public int InstanceId => 0;
}
