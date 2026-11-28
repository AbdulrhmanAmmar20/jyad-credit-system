using System.Net;
using System.Net.Http.Json;
using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Tasks;
using CreditSystem.Infrastructure.Tasks;
using CreditSystem.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CreditSystem.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class TaskExecutionTests
{
    private readonly ApiFactory _factory;

    public TaskExecutionTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Simulation.Reset();
    }

    [Fact]
    public async Task Creating_a_task_is_free()
    {
        var user = await _factory.RegisterAndLoginAsync();

        var task = await user.CreateTaskAsync();

        Assert.Equal(WorkTaskStatus.Pending, task.Status);
        Assert.Null(task.Cost);
        Assert.Equal(500, await user.BalanceAsync());
    }

    [Fact]
    public async Task Successful_task_is_charged_its_cost_once()
    {
        _factory.Simulation.Cost = () => 7;
        var user = await _factory.RegisterAndLoginAsync();
        var task = await user.CreateTaskAsync();

        var response = await user.ExecuteAsync(task.Id);
        var finished = await user.WaitUntilFinishedAsync(task.Id);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(WorkTaskStatus.Succeeded, finished.Status);
        Assert.Equal(7, finished.Cost);
        Assert.Equal(493, await user.BalanceAsync());
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Concurrent_retries_of_the_same_execute_call_charge_exactly_once()
    {
        _factory.Simulation.Cost = () => 9;
        var user = await _factory.RegisterAndLoginAsync();
        var task = await user.CreateTaskAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => user.ExecuteAsync(task.Id)));
        await user.WaitUntilFinishedAsync(task.Id);
        var lateRetry = await user.ExecuteAsync(task.Id);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Accepted),
            r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(HttpStatusCode.OK, lateRetry.StatusCode);

        var charges = await _factory.QueryDbAsync(db => db.CreditTransactions.CountAsync(t => t.TaskId == task.Id));
        Assert.Equal(1, charges);
        Assert.Equal(491, await user.BalanceAsync());
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Task_is_rejected_without_deduction_when_cost_exceeds_balance()
    {
        _factory.Simulation.Cost = () => 15;
        var user = await _factory.RegisterAndLoginAsync();

        // 33 x 15 = 495 leaves 5 credits, less than the next task's cost.
        foreach (var t in await user.CreateTasksAsync(33))
        {
            await user.ExecuteAsync(t.Id);
        }
        Assert.Equal(5, await user.BalanceAsync());

        var unaffordable = await user.CreateTaskAsync();
        var response = await user.ExecuteAsync(unaffordable.Id);
        var body = await response.Content.ReadFromJsonAsync<Api.Tasks.TaskResponse>(TaskApi.Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(WorkTaskStatus.Rejected, body!.Status);
        Assert.Equal(5, await user.BalanceAsync());
        var charges = await _factory.QueryDbAsync(db => db.CreditTransactions.CountAsync(t => t.TaskId == unaffordable.Id));
        Assert.Equal(0, charges);
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Failed_task_keeps_its_charge()
    {
        _factory.Simulation.Cost = () => 12;
        _factory.Simulation.Fails = true;
        var user = await _factory.RegisterAndLoginAsync();
        var task = await user.CreateTaskAsync();

        await user.ExecuteAsync(task.Id);
        var finished = await user.WaitUntilFinishedAsync(task.Id);

        Assert.Equal(WorkTaskStatus.Failed, finished.Status);
        Assert.Equal(WorkTask.SimulatedFailureReason, finished.FailureReason);
        Assert.Equal(488, await user.BalanceAsync());
        var ledger = await _factory.QueryDbAsync(db =>
            db.CreditTransactions.Where(t => t.UserId == user.Id).Select(t => t.Type).ToListAsync());
        Assert.Equal([CreditTransactionType.SignupBonus, CreditTransactionType.TaskCharge], ledger.Order());
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Parallel_executions_never_overdraw_the_balance()
    {
        // 500 / 7 = 71 affordable tasks with 3 credits left over. Firing 100 at once must
        // charge exactly 71 of them and reject the other 29, no matter how they interleave.
        _factory.Simulation.Cost = () => 7;
        var user = await _factory.RegisterAndLoginAsync();
        var tasks = await user.CreateTasksAsync(100);

        await Task.WhenAll(tasks.Select(t => user.ExecuteAsync(t.Id)));
        var finished = await Task.WhenAll(tasks.Select(t => user.WaitUntilFinishedAsync(t.Id)));

        Assert.Equal(71, finished.Count(t => t.Status == WorkTaskStatus.Succeeded));
        Assert.Equal(29, finished.Count(t => t.Status == WorkTaskStatus.Rejected));
        Assert.Equal(3, await user.BalanceAsync());
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Parallel_executions_with_random_costs_drain_the_balance_but_never_below_zero()
    {
        var user = await _factory.RegisterAndLoginAsync();
        var tasks = await user.CreateTasksAsync(150);

        await Task.WhenAll(tasks.Select(t => user.ExecuteAsync(t.Id)));
        var finished = await Task.WhenAll(tasks.Select(t => user.WaitUntilFinishedAsync(t.Id)));

        var charged = finished.Where(t => t.Status == WorkTaskStatus.Succeeded).Sum(t => t.Cost!.Value);
        var balance = await user.BalanceAsync();
        Assert.Contains(finished, t => t.Status == WorkTaskStatus.Rejected);
        Assert.All(finished.Where(t => t.Status == WorkTaskStatus.Rejected), t => Assert.True(t.Cost > balance));
        Assert.Equal(500 - charged, balance);
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }

    [Fact]
    public async Task Task_abandoned_mid_run_is_failed_by_the_reaper_and_not_refunded()
    {
        // Simulates a crash: the worker never reports back, so the task is stuck in Running.
        _factory.Simulation.Cost = () => 4;
        _factory.Simulation.Duration = TimeSpan.FromHours(1);
        var user = await _factory.RegisterAndLoginAsync();
        var task = await user.CreateTaskAsync();
        await user.ExecuteAsync(task.Id);
        Assert.Equal(WorkTaskStatus.Running, (await user.GetTaskAsync(task.Id)).Status);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var executions = scope.ServiceProvider.GetRequiredService<TaskExecutionService>();
            await executions.FailAbandonedAsync(DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        }

        var reaped = await user.GetTaskAsync(task.Id);
        Assert.Equal(WorkTaskStatus.Failed, reaped.Status);
        Assert.Equal(WorkTask.AbandonedFailureReason, reaped.FailureReason);
        Assert.Equal(496, await user.BalanceAsync());
        await _factory.AssertLedgerMatchesBalanceAsync(user.Id);
    }
}
