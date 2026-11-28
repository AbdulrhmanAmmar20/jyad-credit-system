using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Tasks;

// Resolves tasks left Running by a crash or restart. Runs once at startup, then periodically.
public sealed class AbandonedTaskReaper(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<TaskExecutionOptions> options,
    ILogger<AbandonedTaskReaper> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ReaperInterval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var failed = await scope.ServiceProvider.GetRequiredService<TaskExecutionService>()
                    .FailAbandonedAsync(clock.GetUtcNow(), stoppingToken);

                if (failed > 0)
                {
                    logger.LogWarning("Marked {Count} abandoned task(s) as Failed", failed);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Abandoned task sweep failed; retrying next tick");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
