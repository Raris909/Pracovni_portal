using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Networks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Portal.IntegrationTests;

public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly INetwork network = new NetworkBuilder().Build();
    private readonly PostgreSqlContainer database;

    public ApiFixture()
    {
        database = new PostgreSqlBuilder("postgres:17-alpine")
            .WithNetwork(network)
            .WithNetworkAliases("postgres")
            .Build();
    }

    public async Task InitializeAsync()
    {
        await database.StartAsync();
        var connection = new NpgsqlConnectionStringBuilder(database.GetConnectionString());
        var migrations = new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "Database", "migrations"));
        await using var flyway = new ContainerBuilder("flyway/flyway:13.13.0")
            .WithNetwork(network)
            .WithResourceMapping(migrations, "/flyway/migrations")
            .WithEnvironment("FLYWAY_URL", $"jdbc:postgresql://postgres:5432/{connection.Database}")
            .WithEnvironment("FLYWAY_USER", connection.Username!)
            .WithEnvironment("FLYWAY_PASSWORD", connection.Password!)
            .WithEnvironment("FLYWAY_DEFAULT_SCHEMA", "portal")
            .WithEnvironment("FLYWAY_LOCATIONS", "filesystem:/flyway/migrations")
            .WithCommand("migrate")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Successfully applied",
                options => options.WithMode(WaitStrategyMode.OneShot).WithTimeout(TimeSpan.FromMinutes(1))))
            .Build();

        await flyway.StartAsync();
        if (await flyway.GetExitCodeAsync() != 0)
        {
            var (stdout, stderr) = await flyway.GetLogsAsync();
            throw new InvalidOperationException($"Flyway migration failed.\n{stdout}\n{stderr}");
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Portal"] = database.GetConnectionString(),
                ["Jwt:SigningKey"] = new string('t', 64),
                ["RateLimiting:AuthPermitLimit"] = "100000"
            }));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
        await network.DisposeAsync();
    }

    public async Task<object?> QueryAsync(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter);
        return await command.ExecuteScalarAsync();
    }
}
