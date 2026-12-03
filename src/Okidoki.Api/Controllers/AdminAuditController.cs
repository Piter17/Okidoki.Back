using Microsoft.AspNetCore.Authorization;
using Okidoki.Api.Authorization;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Controllers;

[ApiController]
[Authorize(Policy = SystemAuthorizationPolicies.Administrator)]
[Route("api/admin/audit")]
public sealed class AdminAuditController(IAuditLogReader reader) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditLogEntry>>> Query(
        [FromQuery] AuditLogQueryRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await reader.QueryAsync(request.ToQuery(), cancellationToken));
    }
}
