using System.Diagnostics;
using System.Security.Claims;
using CreditSystem.Api.Auth;
using CreditSystem.Domain.Tasks;
using CreditSystem.Infrastructure.Persistence;
using CreditSystem.Infrastructure.Tasks;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.Api.Tasks;

public sealed record CreateTaskRequest(string? Name);

public sealed record TaskResponse(
    Guid Id,
    string Name,
    WorkTaskStatus Status,
    int? Cost,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason)
{
    public static TaskResponse From(WorkTask t) =>
        new(t.Id, t.Name, t.Status, t.Cost, t.CreatedAt, t.StartedAt, t.CompletedAt, t.FailureReason);
}

public static class TaskEndpoints
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/tasks")
            .WithTags("Tasks")
            .RequireAuthorization();

        group.MapPost("", Create)
            .Produces<TaskResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapGet("", List).Produces<TaskResponse[]>();

        group.MapGet("/{id:guid}", Get)
            .Produces<TaskResponse>()
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/execute", Execute)
            .Produces<TaskResponse>(StatusCodes.Status202Accepted)
            .Produces<TaskResponse>()
            .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> Create(
        CreateTaskRequest request,
        ClaimsPrincipal principal,
        CreditDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > TaskRules.MaxNameLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = [$"Name is required and must be at most {TaskRules.MaxNameLength} characters."],
            });
        }

        var task = WorkTask.Create(principal.GetUserId(), name, clock.GetUtcNow());
        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/tasks/{task.Id}", TaskResponse.From(task));
    }

    private static async Task<IResult> List(
        ClaimsPrincipal principal,
        CreditDbContext db,
        CancellationToken ct,
        int limit = DefaultPageSize)
    {
        var userId = principal.GetUserId();

        var tasks = await db.Tasks
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(Math.Clamp(limit, 1, MaxPageSize))
            .ToListAsync(ct);

        return Results.Ok(tasks.Select(TaskResponse.From));
    }

    // Someone else's task returns 404, not 403, so task ids can't be probed for existence.
    private static async Task<IResult> Get(Guid id, ClaimsPrincipal principal, CreditDbContext db, CancellationToken ct)
    {
        var userId = principal.GetUserId();

        var task = await db.Tasks
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);

        return task is null ? Results.NotFound() : Results.Ok(TaskResponse.From(task));
    }

    // 202 when this call started the task (poll GET /tasks/{id} for the result).
    // 200 when the task was already resolved or running: either it was just rejected,
    // or this is a retry, which returns the current state and charges nothing.
    private static async Task<IResult> Execute(
        Guid id,
        ClaimsPrincipal principal,
        TaskExecutionService executions,
        CancellationToken ct)
    {
        var result = await executions.StartAsync(principal.GetUserId(), id, ct);

        return result.Outcome switch
        {
            StartOutcome.NotFound => Results.NotFound(),
            StartOutcome.Started => Results.Accepted($"/tasks/{id}", TaskResponse.From(result.Task!)),
            StartOutcome.Rejected or StartOutcome.AlreadyExecuted => Results.Ok(TaskResponse.From(result.Task!)),
            _ => throw new UnreachableException(),
        };
    }
}
