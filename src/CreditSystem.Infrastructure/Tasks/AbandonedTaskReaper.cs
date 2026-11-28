using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Tasks;

// Resolves tasks left Running by a crash or restart.
public sealed class AbandonedTaskReaper(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<TaskExecutionOptions> options,
    ILogger<AbandonedTaskReaper> logger) : PeriodicJob(scopes, clock, logger)
{
    protected override TimeSpan Interval => options.Value.ReaperInterval;

    protected override async Task RunOnceAsync(IServiceProvider services, DateTimeOffset now, CancellationToken ct)
    {
        var failed = await services.GetRequiredService<TaskExecutionService>().FailAbandonedAsync(now, ct);
        if (failed > 0)
        {
            logger.LogWarning("Marked {Count} abandoned task(s) as Failed", failed);
        }
    }
}
