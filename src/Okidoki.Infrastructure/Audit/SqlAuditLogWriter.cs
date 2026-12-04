using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Audit;

public sealed class SqlAuditLogWriter(
    AppDbContext context,
    IServiceScopeFactory scopeFactory,
    IAuditEnvironment environment,
    IHostApplicationLifetime applicationLifetime
) : IAuditLogWriter
{
    public async Task AppendAsync(
        AuditLogEntry entry,
        CancellationToken cancellationToken = default
    )
    {
        var message = new AuditOutboxMessage
        {
            Id = entry.Id,
            Environment = environment.Environment,
            Region = environment.Region,
            OccurredAtUtc = entry.OccurredAtUtc,
            CreatedAtUtc = DateTime.UtcNow,
            Payload = JsonSerializer.Serialize(
                new AuditEventEnvelope
                {
                    Environment = environment.Environment,
                    Region = environment.Region,
                    InstanceId = environment.InstanceId,
                    Entry = entry,
                }
            ),
        };

        if (entry.Outcome == AuditLogOutcome.Succeeded)
        {
            context.AuditOutbox.Add(message);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.AuditOutbox.Add(message);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var auditCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            timeout.Token,
            applicationLifetime.ApplicationStopping
        );
        await database.SaveChangesAsync(auditCancellation.Token);
    }
}
