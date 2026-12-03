using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Okidoki.Infrastructure.Data;
using Okidoki.Redis;
using StackExchange.Redis;

namespace Okidoki.Api.Initialization;

public static class GuildAuthorizationRebuildCommand
{
    public static async Task<int> RunAsync(string[] args, IConfiguration configuration)
    {
        long? guildId;
        if (args.Length == 1 && args[0] == "all")
        {
            guildId = null;
        }
        else if (args.Length == 2 && args[0] == "guild"
            && long.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0)
        {
            guildId = id;
        }
        else
        {
            Console.Error.WriteLine("Usage: rebuild-guild-authorization all | guild <positive-guild-id>");
            return 2;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        try
        {
            var sqlConnection = configuration.GetConnectionString("AppDb")
                ?? throw new InvalidOperationException("ConnectionStrings:AppDb must be configured.");
            var redisConnection = configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis must be configured.");
            var keyPrefix = configuration["GuildAuthorizationRedis:KeyPrefix"];
            if (string.IsNullOrWhiteSpace(keyPrefix))
                throw new InvalidOperationException("GuildAuthorizationRedis:KeyPrefix must be configured.");

            Console.WriteLine($"Redis key prefix: {keyPrefix}");
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(new SqlConnectionStringBuilder(sqlConnection)
                {
                    MultipleActiveResultSets = true,
                }.ConnectionString)
                .Options;
            await using var context = new AppDbContext(options);
            await using var connection = await ConnectionMultiplexer.ConnectAsync(redisConnection);
            var store = new RedisGuildAuthorizationStore(connection, keyPrefix);
            var processor = new GuildAuthorizationOutboxProcessor(context, store);
            await new GuildAuthorizationRebuild(context, processor)
                .RunAsync(guildId, Console.Out, cancellation.Token);
            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Rebuild cancelled; any committed entries remain in the outbox until processed.");
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Rebuild failed: {exception}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }
}
