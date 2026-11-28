using System.Data.Common;
using System.Net.Http.Json;
using CreditSystem.Api.Me;
using CreditSystem.Domain.Credits;
using CreditSystem.Infrastructure.Credits;
using CreditSystem.Infrastructure.Persistence;
using CreditSystem.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CreditSystem.IntegrationTests;

// These tests call GrantService directly with a chosen "now" instead of waiting days.
// The scheduler in the test host keeps running on the real clock, where nothing is due yet.
[Collection(ApiCollection.Name)]
public sealed class GrantTests
{
    private readonly ApiFactory _factory;

    public GrantTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Simulation.Reset();
    }

    [Fact]
    public async Task No_grant_before_three_days()
    {
        var (user, registeredAt) = await RegisterAsync();

        await RunGrantsAsync(registeredAt.AddDays(3).AddSeconds(-1));

        Assert.Equal(500, await user.BalanceAsync());
        Assert.Empty(await GrantPeriodsAsync(user.Id));
    }

    [Fact]
    public async Task Grant_of_10_is_applied_three_days_after_registration()
    {
        var (user, registeredAt) = await RegisterAsync();

        await RunGrantsAsync(registeredAt.AddDays(3));

        var credits = await user.Client.GetFromJsonAsync<CreditsResponse>("/me/credits", TaskApi.Json);
        Assert.Equal(510, credits!.Balance);
        Assert.Equal(1, credits.GrantsApplied);
        Assert.Equal(registeredAt.AddDays(6), credits.NextGrantAt);
        Assert.Equal([1], await GrantPeriodsAsync(user.Id));
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Missed_grants_are_caught_up_after_downtime_and_schedule_stays_anchored_to_registration()
    {
        var (user, registeredAt) = await RegisterAsync();

        // Nothing ran for 9+ days: periods 1, 2 and 3 are all owed.
        await RunGrantsAsync(registeredAt.AddDays(9).AddHours(5));

        var credits = await user.Client.GetFromJsonAsync<CreditsResponse>("/me/credits", TaskApi.Json);
        Assert.Equal(530, credits!.Balance);
        Assert.Equal([1, 2, 3], await GrantPeriodsAsync(user.Id));
        Assert.Equal(registeredAt.AddDays(12), credits.NextGrantAt);
    }

    [Fact]
    public async Task Running_the_scheduler_again_does_not_grant_twice()
    {
        var (user, registeredAt) = await RegisterAsync();
        var now = registeredAt.AddDays(3).AddMinutes(1);

        await RunGrantsAsync(now);
        await RunGrantsAsync(now);
        await RunGrantsAsync(now.AddMinutes(1));

        Assert.Equal(510, await user.BalanceAsync());
        Assert.Equal([1], await GrantPeriodsAsync(user.Id));
    }

    [Fact]
    public async Task Concurrent_scheduler_instances_grant_each_period_exactly_once()
    {
        var (user, registeredAt) = await RegisterAsync();
        var now = registeredAt.AddDays(9).AddMinutes(1);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RunGrantsAsync(now)));

        Assert.Equal(530, await user.BalanceAsync());
        Assert.Equal([1, 2, 3], await GrantPeriodsAsync(user.Id));
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Crash_midway_through_a_grant_leaves_nothing_applied_and_the_next_run_applies_it_once()
    {
        var (user, registeredAt) = await RegisterAsync();
        var now = registeredAt.AddDays(3).AddMinutes(1);

        // The ledger rows get inserted, then the process "dies" before the account update.
        await using (var crashing = CreateDbContext(new CrashOnAccountUpdate()))
        {
            var service = new GrantService(crashing, Options.Create(new GrantOptions()));
            await Assert.ThrowsAsync<SimulatedCrashException>(() => service.ApplyDueGrantsAsync(now, CancellationToken.None));
        }

        Assert.Equal(500, await user.BalanceAsync());
        Assert.Empty(await GrantPeriodsAsync(user.Id));

        await RunGrantsAsync(now);

        Assert.Equal(510, await user.BalanceAsync());
        Assert.Equal([1], await GrantPeriodsAsync(user.Id));
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Grants_and_task_charges_on_the_same_account_interleave_without_losing_updates()
    {
        var (user, registeredAt) = await RegisterAsync();
        var tasks = await user.CreateTasksAsync(40);
        var now = registeredAt.AddDays(3);

        var executions = Task.WhenAll(tasks.Select(t => user.ExecuteAsync(t.Id)));
        var grants = Task.Run(async () =>
        {
            // SKIP LOCKED may pass over the account while a charge holds it; keep trying.
            while ((await GrantPeriodsAsync(user.Id)).Count == 0)
            {
                await RunGrantsAsync(now);
            }
        });
        await Task.WhenAll(executions, grants);
        await Task.WhenAll(tasks.Select(t => user.WaitUntilFinishedAsync(t.Id)));

        Assert.Equal([1], await GrantPeriodsAsync(user.Id));
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    private async Task<(TestUser User, DateTimeOffset RegisteredAt)> RegisterAsync()
    {
        var user = await _factory.RegisterAndLoginAsync();
        var me = await user.Client.GetFromJsonAsync<MeResponse>("/me", TaskApi.Json);
        return (user, me!.RegisteredAt);
    }

    private async Task RunGrantsAsync(DateTimeOffset now)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GrantService>().ApplyDueGrantsAsync(now, CancellationToken.None);
    }

    private Task<List<int>> GrantPeriodsAsync(Guid userId) =>
        _factory.QueryDbAsync(async db =>
        {
            var keys = await db.CreditTransactions
                .Where(t => t.UserId == userId && t.Type == CreditTransactionType.ScheduledGrant)
                .Select(t => t.IdempotencyKey)
                .ToListAsync();
            return keys.Select(k => int.Parse(k[(k.LastIndexOf(':') + 1)..])).Order().ToList();
        });

    private CreditDbContext CreateDbContext(IInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<CreditDbContext>()
            .UseNpgsql(_factory.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptor)
            .Options);

    private sealed class SimulatedCrashException() : Exception("Simulated crash");

    private sealed class CrashOnAccountUpdate : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText.TrimStart();
            if (sql.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) && sql.Contains("credit_accounts"))
            {
                throw new SimulatedCrashException();
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
