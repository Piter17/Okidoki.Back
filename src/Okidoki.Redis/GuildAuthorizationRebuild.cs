using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Redis;

public sealed class GuildAuthorizationRebuild(
    AppDbContext context,
    GuildAuthorizationOutboxProcessor processor)
{
    public async Task RunAsync(
        long? guildId,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        if (guildId is <= 0)
            throw new ArgumentOutOfRangeException(nameof(guildId));

        long firstId;
        long lastId;
        long total;
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = guildId.HasValue
                ? """
                  DECLARE @inserted TABLE ([Id] bigint NOT NULL);
                  INSERT INTO [GuildAuthorizationOutbox] ([GuildId], [CreatedAtUtc])
                  OUTPUT INSERTED.[Id] INTO @inserted
                  VALUES (@guildId, SYSUTCDATETIME());
                  SELECT MIN([Id]), MAX([Id]), COUNT_BIG(*) FROM @inserted;
                  """
                : """
                  DECLARE @inserted TABLE ([Id] bigint NOT NULL);
                  INSERT INTO [GuildAuthorizationOutbox] ([GuildId], [CreatedAtUtc])
                  OUTPUT INSERTED.[Id] INTO @inserted
                  SELECT [Id], SYSUTCDATETIME() FROM [Guilds];
                  SELECT MIN([Id]), MAX([Id]), COUNT_BIG(*) FROM @inserted;
                  """;
            if (guildId.HasValue)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@guildId";
                parameter.DbType = DbType.Int64;
                parameter.Value = guildId.Value;
                command.Parameters.Add(parameter);
            }

            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                total = reader.GetInt64(2);
                firstId = total == 0 ? 0 : reader.GetInt64(0);
                lastId = total == 0 ? 0 : reader.GetInt64(1);
            }
            await transaction.CommitAsync(cancellationToken);
        }

        await output.WriteLineAsync($"Queued {total} guild authorization refresh(es).");
        if (total == 0)
            return;

        long previous = -1;
        while (true)
        {
            var remaining = await context.GuildAuthorizationOutbox.AsNoTracking()
                .LongCountAsync(x => x.Id >= firstId && x.Id <= lastId, cancellationToken);
            if (remaining != previous)
            {
                await output.WriteLineAsync($"Outbox entries remaining in rebuild range: {remaining}.");
                previous = remaining;
            }
            if (remaining == 0)
            {
                await output.WriteLineAsync("Rebuild entries have been published.");
                return;
            }

            var processed = 0;
            while (processed < 100 && await processor.ProcessOneAsync(cancellationToken))
                processed++;

            if (processed == 0)
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}
