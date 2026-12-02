using Testcontainers.MsSql;

namespace Okidoki.Api.Tests.Support.Fixtures;

public sealed class SqlServerFixture : IAsyncDisposable
{
    private readonly Lazy<MsSqlContainer> container = new(() =>
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04").Build());
    private readonly Lazy<Task> start;

    public SqlServerFixture()
    {
        start = new Lazy<Task>(() => container.Value.StartAsync());
    }

    public async Task<string> GetConnectionStringAsync()
    {
        await start.Value;
        return container.Value.GetConnectionString();
    }

    public async ValueTask DisposeAsync()
    {
        if (container.IsValueCreated)
            await container.Value.DisposeAsync();
    }
}
