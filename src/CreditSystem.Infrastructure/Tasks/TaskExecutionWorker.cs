using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Tasks;

// Runs started tasks in the background. Each task gets its own async flow, so many tasks
// (including several for the same user) run at once, capped by MaxConcurrentExecutions.
public sealed class TaskExecutionWorker(
    TaskExecutionQueue queue,
    IServiceScopeFactory scopes,
    ITaskSimulation simulation,
    TimeProvider clock,
    IOptions<TaskExecutionOptions> options,
    ILogger<TaskExecutionWorker> logger) : BackgroundService
{
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrentExecutions);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var taskId in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await _slots.WaitAsync(stoppingToken);
            _ = RunAsync(taskId, stoppingToken);
        }
    }

    private async Task RunAsync(Guid taskId, CancellationToken stoppingToken)
    {
        try
        {
            var run = simulation.NextRun();
            await Task.Delay(run.Duration, clock, stoppingToken);

            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TaskExecutionService>()
                .CompleteAsync(taskId, run.Fails, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down. The task stays Running and the reaper fails it when its lease expires.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Execution of task {TaskId} crashed; the reaper will fail it", taskId);
        }
        finally
        {
            _slots.Release();
        }
    }
}
