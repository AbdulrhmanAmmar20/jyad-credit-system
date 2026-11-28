using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CreditSystem.Api.Me;
using CreditSystem.Api.Tasks;
using CreditSystem.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.IntegrationTests.Infrastructure;

public static class TaskApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<TaskResponse> CreateTaskAsync(this TestUser user, string name = "work")
    {
        var response = await user.Client.PostAsJsonAsync("/tasks", new CreateTaskRequest(name));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TaskResponse>(Json))!;
    }

    public static async Task<TaskResponse[]> CreateTasksAsync(this TestUser user, int count)
    {
        var tasks = new TaskResponse[count];
        for (var i = 0; i < count; i++)
        {
            tasks[i] = await user.CreateTaskAsync($"task-{i}");
        }
        return tasks;
    }

    public static Task<HttpResponseMessage> ExecuteAsync(this TestUser user, Guid taskId) =>
        user.Client.PostAsync($"/tasks/{taskId}/execute", content: null);

    public static async Task<TaskResponse> GetTaskAsync(this TestUser user, Guid taskId) =>
        (await user.Client.GetFromJsonAsync<TaskResponse>($"/tasks/{taskId}", Json))!;

    public static async Task<TaskResponse> WaitUntilFinishedAsync(this TestUser user, Guid taskId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var task = await user.GetTaskAsync(taskId);
            if (task.Status is not (WorkTaskStatus.Pending or WorkTaskStatus.Running))
            {
                return task;
            }
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Task {taskId} still {task.Status} after 15s.");
            }
            await Task.Delay(25);
        }
    }

    public static async Task<int> BalanceAsync(this TestUser user) =>
        (await user.Client.GetFromJsonAsync<MeResponse>("/me", Json))!.Balance;

    // The invariant behind every credit test: the cached balance is never negative and
    // always equals the sum of the user's ledger entries.
    public static async Task AssertLedgerMatchesBalanceAsync(this ApiFactory factory, Guid userId)
    {
        var (balance, ledgerSum) = await factory.QueryDbAsync(async db =>
        (
            await db.CreditAccounts.Where(a => a.UserId == userId).Select(a => a.Balance).SingleAsync(),
            await db.CreditTransactions.Where(t => t.UserId == userId).SumAsync(t => t.Amount)
        ));

        Assert.True(balance >= 0, $"Balance went negative: {balance}");
        Assert.Equal(ledgerSum, balance);
    }
}
