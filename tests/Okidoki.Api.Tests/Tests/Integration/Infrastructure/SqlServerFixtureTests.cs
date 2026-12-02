
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests.Tests.Integration.Infrastructure;

[Collection(SqlIntegrationCollection.Name)]
public sealed class SqlServerFixtureTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task FactoriesShareServerButHaveIsolatedDatabases()
    {
        var token = TestContext.Current.CancellationToken;
        await using var first = new ApiWebApplicationFactory(sqlServer);
        await using var second = new ApiWebApplicationFactory(sqlServer);
        await Task.WhenAll(first.InitializeAsync().AsTask(), second.InitializeAsync().AsTask());

        await using var firstScope = first.Services.CreateAsyncScope();
        await using var secondScope = second.Services.CreateAsyncScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstConnection = new SqlConnectionStringBuilder(firstDb.Database.GetConnectionString());
        var secondConnection = new SqlConnectionStringBuilder(secondDb.Database.GetConnectionString());

        firstConnection.DataSource.Should().Be(secondConnection.DataSource);
        firstConnection.InitialCatalog.Should().NotBe(secondConnection.InitialCatalog);

        await firstDb.Database.ExecuteSqlRawAsync("CREATE TABLE [FixtureIsolationTest] ([Id] int NOT NULL)", token);
        var tableCount = await secondDb.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = 'FixtureIsolationTest'").SingleAsync(token);
        tableCount.Should().Be(0);
    }
}
