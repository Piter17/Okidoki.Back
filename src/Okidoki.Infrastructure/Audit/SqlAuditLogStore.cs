using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Infrastructure.Audit;

public sealed class SqlAuditLogStore(AppDbContext context, IServiceScopeFactory scopeFactory)
    : IAuditLogWriter,
        IAuditLogReader
{
    public const int MaxQueryLimit = 500;

    public async Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        if (entry.Outcome == AuditLogOutcome.Succeeded)
        {
            // Flushed by the command's unit of work, so the entry commits atomically with the change it describes.
            context.AuditLog.Add(entry);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.AuditLog.Add(entry);
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(
        AuditLogQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var entries = context.AuditLog.AsNoTracking();

        if (query.ActorId is { } actorId)
            entries = entries.Where(x => x.ActorId == actorId);
        if (query.Action is { } action)
            entries = entries.Where(x => x.Action == action);
        if (query.TargetKind is { } targetKind)
            entries = entries.Where(x => x.TargetKind == targetKind);
        if (query.TargetId is { } targetId)
            entries = entries.Where(x => x.TargetId == targetId);
        if (query.Outcome is { } outcome)
            entries = entries.Where(x => x.Outcome == outcome);
        if (query.FromUtc is { } from)
            entries = entries.Where(x => x.OccurredAtUtc >= from);
        if (query.ToUtc is { } to)
            entries = entries.Where(x => x.OccurredAtUtc < to);
        if (query.BeforeId is { } beforeId)
            entries = entries.Where(x => x.Id < beforeId);

        return await entries
            .OrderByDescending(x => x.Id)
            .Take(Math.Clamp(query.Limit, 1, MaxQueryLimit))
            .ToListAsync(cancellationToken);
    }
}
