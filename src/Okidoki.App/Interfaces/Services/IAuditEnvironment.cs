namespace Okidoki.App.Interfaces.Services;

public interface IAuditEnvironment
{
    string Environment { get; }
    string Region { get; }
    int InstanceId { get; }
}
