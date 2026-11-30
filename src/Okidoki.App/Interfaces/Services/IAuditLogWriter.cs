namespace Okidoki.App.Interfaces.Services;

public interface IAuditLogWriter
{
    /// <summary>
    /// Called at the end of a command mediation, before its unit of work commits.
    /// A succeeded entry should be persisted together with the command's changes when the store supports it;
    /// any other outcome must be persisted independently, because the command's changes are rolled back.
    /// </summary>
    Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);
}
