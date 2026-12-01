namespace Okidoki.App.Interfaces.Services;

public interface IAuditLogWriter
{
    /// <summary>
    /// Called at the end of a command mediation, before its unit of work commits.
    /// A succeeded entry participates in the command's unit of work. Any other outcome is
    /// persisted independently because the command's changes are rolled back, and should not
    /// be lost solely because the original request token was canceled.
    /// </summary>
    Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);
}
