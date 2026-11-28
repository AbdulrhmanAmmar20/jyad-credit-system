using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Tasks;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Tasks;

public sealed record SimulatedRun(TimeSpan Duration, bool Fails);

// The only source of randomness in task execution, so tests can swap in fixed values.
public interface ITaskSimulation
{
    int NextCost();
    SimulatedRun NextRun();
}

public sealed class RandomTaskSimulation(IOptions<TaskExecutionOptions> options) : ITaskSimulation
{
    public int NextCost() => Random.Shared.Next(CreditRules.MinTaskCost, CreditRules.MaxTaskCost + 1);

    public SimulatedRun NextRun()
    {
        var duration = TaskRules.MinDuration + (TaskRules.MaxDuration - TaskRules.MinDuration) * Random.Shared.NextDouble();

        if (Random.Shared.NextDouble() >= options.Value.FailureRate)
        {
            return new SimulatedRun(duration, Fails: false);
        }

        // A failing task dies somewhere in the middle of its run, not at the very end.
        return new SimulatedRun(duration * (0.2 + 0.6 * Random.Shared.NextDouble()), Fails: true);
    }
}
