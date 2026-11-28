using System.Net;
using System.Net.Http.Json;
using CreditSystem.Api.Tasks;
using CreditSystem.Domain.Tasks;
using CreditSystem.IntegrationTests.Infrastructure;

namespace CreditSystem.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class TaskAccessTests
{
    private readonly ApiFactory _factory;

    public TaskAccessTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Simulation.Reset();
    }

    [Fact]
    public async Task Another_users_task_cannot_be_read()
    {
        var owner = await _factory.RegisterAndLoginAsync();
        var intruder = await _factory.RegisterAndLoginAsync();
        var task = await owner.CreateTaskAsync();

        var response = await intruder.Client.GetAsync($"/tasks/{task.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Another_users_task_cannot_be_executed_or_charged()
    {
        var owner = await _factory.RegisterAndLoginAsync();
        var intruder = await _factory.RegisterAndLoginAsync();
        var task = await owner.CreateTaskAsync();

        var response = await intruder.ExecuteAsync(task.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(WorkTaskStatus.Pending, (await owner.GetTaskAsync(task.Id)).Status);
        Assert.Equal(500, await owner.BalanceAsync());
        Assert.Equal(500, await intruder.BalanceAsync());
    }

    [Fact]
    public async Task Task_list_only_contains_the_callers_tasks()
    {
        var owner = await _factory.RegisterAndLoginAsync();
        var other = await _factory.RegisterAndLoginAsync();
        var mine = await owner.CreateTaskAsync("mine");
        await other.CreateTaskAsync("theirs");

        var list = await owner.Client.GetFromJsonAsync<TaskResponse[]>("/tasks", TaskApi.Json);

        Assert.Equal([mine.Id], list!.Select(t => t.Id));
    }

    [Fact]
    public async Task Executing_an_unknown_task_returns_404()
    {
        var user = await _factory.RegisterAndLoginAsync();

        var response = await user.ExecuteAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/tasks")]
    [InlineData("POST", "/tasks")]
    [InlineData("POST", "/tasks/00000000-0000-0000-0000-000000000001/execute")]
    [InlineData("GET", "/me/credits/transactions")]
    public async Task Endpoints_require_authentication(string method, string url)
    {
        var response = await _factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Task_name_is_required()
    {
        var user = await _factory.RegisterAndLoginAsync();

        var response = await user.Client.PostAsJsonAsync("/tasks", new CreateTaskRequest("   "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
