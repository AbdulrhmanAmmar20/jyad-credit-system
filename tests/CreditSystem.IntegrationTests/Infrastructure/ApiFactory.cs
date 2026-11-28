using CreditSystem.Infrastructure.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace CreditSystem.IntegrationTests.Infrastructure;

// Runs the real API in-process against a disposable PostgreSQL container.
// An in-memory provider would not exercise transactions, locks or constraints,
// which is exactly what these tests need to prove.
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .Build();

    public ControllableTaskSimulation Simulation { get; } = new();

    // Stays under the container's default max_connections (100) during the concurrency tests.
    public string ConnectionString => _postgres.GetConnectionString() + ";Maximum Pool Size=50";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CreditDb", ConnectionString);
        builder.UseSetting("RateLimiting:AuthRequestsPerMinute", "100000");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITaskSimulation>();
            services.AddSingleton<ITaskSimulation>(Simulation);
        });
    }

    public Task InitializeAsync() => _postgres.StartAsync();

    public new async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await base.DisposeAsync();
    }
}

// Every test class in this collection shares one container and runs sequentially,
// which is what makes the shared, mutable Simulation safe to use.
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
