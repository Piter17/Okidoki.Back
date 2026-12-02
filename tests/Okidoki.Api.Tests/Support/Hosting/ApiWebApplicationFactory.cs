using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.Api.Hubs;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Interfaces.Services;
using Okidoki.Infrastructure.Data;
using Okidoki.Infrastructure.RealTime;
using Okidoki.Kafka;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Okidoki.Api.Tests.Support.Hosting;

public sealed class ApiWebApplicationFactory(SqlServerFixture sqlServer)
    : WebApplicationFactory<Program>,
        IAsyncLifetime
{
    private string? connectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IUserPresence>();
            services.AddSingleton<IUserPresence, InMemoryUserPresence>();
            services.RemoveAll<IRealTimeEnvelopeProducer>();
            services.AddSingleton<IRealTimeEnvelopeProducer, InProcessRealTimeEnvelopeProducer>();
            services.RemoveAll<IRealTimeNotifier>();
            services.AddScoped<IRealTimeNotifier>(sp => new KafkaRealTimeNotifier(
                sp.GetRequiredService<IRealTimeEnvelopeProducer>(),
                sp.GetRequiredService<IRealTimeRecipientSource>(),
                sp.GetRequiredService<IGuildAuthorizationService>()));
        });
        builder.UseSetting(
            "ConnectionStrings:AppDb",
            connectionString
                ?? throw new InvalidOperationException(
                    "The test database has not been initialized."
                )
        );
        builder.UseSetting("ConnectionStrings:BlobStorage", "UseDevelopmentStorage=true");
        builder.UseSetting((ImageStorageOptions x) => x.Provider, ImageStorageProvider.Azure);
        builder.UseSetting((AppOptions x) => x.JsonLongAsString, false);
        builder.UseSetting((AppOptions x) => x.SnowflakeMode, SnowflakeMode.Long);
        builder.UseSetting((AppOptions x) => x.AnonymousRegisterPolicy, AnonymousRegister.Allow);
        builder.UseSetting((AppOptions x) => x.InstanceId, 42);
        builder.UseSetting((AppOptions x) => x.SnowflakeMode, SnowflakeMode.Long);
    }

    public async ValueTask InitializeAsync()
    {
        connectionString = new SqlConnectionStringBuilder(
            await sqlServer.GetConnectionStringAsync()
        )
        {
            InitialCatalog = $"OkidokiTest_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using var scope = Services.CreateAsyncScope();

        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await database.Database.MigrateAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (connectionString is not null)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(connectionString)
                .Options;
            await using var database = new AppDbContext(options);
            await database.Database.EnsureDeletedAsync();
        }
    }
}
