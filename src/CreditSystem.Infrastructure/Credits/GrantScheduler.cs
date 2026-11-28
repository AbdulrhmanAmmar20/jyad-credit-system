using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Credits;

public sealed class GrantScheduler(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<GrantOptions> options,
    ILogger<GrantScheduler> logger) : PeriodicJob(scopes, clock, logger)
{
    protected override TimeSpan Interval => options.Value.PollInterval;

    protected override async Task RunOnceAsync(IServiceProvider services, DateTimeOffset now, CancellationToken ct)
    {
        var applied = await services.GetRequiredService<GrantService>().ApplyDueGrantsAsync(now, ct);
        if (applied > 0)
        {
            logger.LogInformation("Applied {Count} scheduled grant(s)", applied);
        }
    }
}
