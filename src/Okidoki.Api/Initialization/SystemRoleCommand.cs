using System.Globalization;
using System.Text.Json;
using IdGen;
using IdGen.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Okidoki.App.Configuration;
using Okidoki.App.Infrastructure.Audit;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Initialization;

public static class SystemRoleCommand
{
    private const string SysOperatorRoleName = nameof(SystemRole.SysOperator);

    public static async Task<int> RunAsync(
        string[] args,
        IConfiguration configuration
    )
    {
        if (
            args.Length != 2
            || args[0] is not ("grant" or "revoke")
            || !long.TryParse(
                args[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId
            )
            || userId <= 0
        )
        {
            Console.Error.WriteLine(
                "Usage: system-role grant <positive-user-id> | system-role revoke <positive-user-id>"
            );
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
            var connectionString = configuration.GetConnectionString("AppDb")
                ?? throw new InvalidOperationException(
                    "ConnectionStrings:AppDb must be configured."
                );
            var environment = configuration["Audit:Environment"]
                ?? throw new InvalidOperationException(
                    "Audit:Environment must be configured."
                );
            var region = configuration["Audit:Region"]
                ?? throw new InvalidOperationException(
                    "Audit:Region must be configured."
                );
            var instanceId = configuration.GetValue<int>("AppConfig:InstanceId");

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(options =>
                options.UseSqlServer(connectionString)
            );
            services
                .AddIdentityCore<Identity>()
                .AddRoles<ApplicationRole>()
                .AddEntityFrameworkStores<AppDbContext>();
            services.Configure<IdentityOptions>(
                configuration.GetSection("Identity")
            );
            services.AddIdGen(instanceId);

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<Identity>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            var ids = scope.ServiceProvider.GetRequiredService<IIdGenerator<long>>();

            await using var transaction = await context.Database.BeginTransactionAsync(
                cancellation.Token
            );
            var user = await users.FindByIdAsync(
                userId.ToString(CultureInfo.InvariantCulture)
            );
            var isGrant = args[0] == "grant";
            if (user is null)
            {
                AppendAuditEntry(
                    context,
                    ids.CreateId(),
                    environment,
                    region,
                    instanceId,
                    isGrant,
                    userId,
                    changed: false,
                    outcome: AuditLogOutcome.Failed,
                    reason: "user-not-found"
                );
                await context.SaveChangesAsync(cancellation.Token);
                await transaction.CommitAsync(cancellation.Token);
                Console.Error.WriteLine($"User {userId} was not found.");
                return 1;
            }

            var isAdministrator = await users.IsInRoleAsync(
                user,
                SysOperatorRoleName
            );
            var changed = isGrant ? !isAdministrator : isAdministrator;
            if (changed)
            {
                if (isGrant && !await roles.RoleExistsAsync(SysOperatorRoleName))
                {
                    var roleResult = await roles.CreateAsync(
                        new ApplicationRole(SysOperatorRoleName)
                    );
                    EnsureSucceeded(roleResult);
                }

                var result = isGrant
                    ? await users.AddToRoleAsync(user, SysOperatorRoleName)
                    : await users.RemoveFromRoleAsync(user, SysOperatorRoleName);
                EnsureSucceeded(result);
            }

            AppendAuditEntry(
                context,
                ids.CreateId(),
                environment,
                region,
                instanceId,
                isGrant,
                userId,
                changed,
                AuditLogOutcome.Succeeded,
                reason: changed ? null : "unchanged"
            );
            await context.SaveChangesAsync(cancellation.Token);
            await transaction.CommitAsync(cancellation.Token);

            Console.WriteLine(
                changed
                    ? $"System operator role {(isGrant ? "granted to" : "revoked from")} user {userId}."
                    : $"User {userId} already {(isGrant ? "has" : "does not have")} the system operator role."
            );
            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Role change cancelled.");
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Role change failed: {exception}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static void EnsureSucceeded(IdentityResult result)
    {
        if (result.Succeeded)
            return;

        throw new InvalidOperationException(
            string.Join("; ", result.Errors.Select(x => $"{x.Code}: {x.Description}"))
        );
    }

    private static void AppendAuditEntry(
        AppDbContext context,
        long id,
        string environment,
        string region,
        int instanceId,
        bool isGrant,
        long userId,
        bool changed,
        AuditLogOutcome outcome,
        string? reason
    )
    {
        var occurredAtUtc = DateTime.UtcNow;
        var entry = new AuditLogEntry
        {
            Id = id,
            Action = isGrant ? "system.role.grant" : "system.role.revoke",
            Category = AuditCategories.Security,
            Outcome = outcome,
            ActorKind = "operator",
            ActorId = "system-role-cli",
            TargetKind = AuditTargets.User,
            TargetId = userId.ToString(CultureInfo.InvariantCulture),
            Reason = reason,
            MessageType = typeof(SystemRoleCommand).FullName!,
            OccurredAtUtc = occurredAtUtc,
            Duration = TimeSpan.Zero,
            Properties =
            {
                ["role"] = SysOperatorRoleName,
                ["changed"] = changed.ToString(CultureInfo.InvariantCulture),
            },
        };
        context.AuditOutbox.Add(
            new AuditOutboxMessage
            {
                Id = id,
                Environment = environment,
                Region = region,
                OccurredAtUtc = occurredAtUtc,
                CreatedAtUtc = occurredAtUtc,
                Payload = JsonSerializer.Serialize(
                    new AuditEventEnvelope
                    {
                        Environment = environment,
                        Region = region,
                        InstanceId = instanceId,
                        Entry = entry,
                    }
                ),
            }
        );
    }
}
