using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Services;

public sealed class MissingAuditLogReader : IAuditLogReader
{
    public Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        AuditLogQuery query,
        CancellationToken cancellationToken = default
    ) =>
        throw new InvalidOperationException(
            "Audit:S3 must be configured to read audit logs through the API."
        );
}
