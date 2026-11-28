using CreditSystem.Domain.Credits;
using CreditSystem.Infrastructure.Tasks;

namespace CreditSystem.IntegrationTests.Infrastructure;

// Lets a test pin the cost, duration and outcome of task runs.
// Defaults: random cost (as in production), instant run, success.
public sealed class ControllableTaskSimulation : ITaskSimulation
{
    public Func<int> Cost { get; set; } = RandomCost;
    public TimeSpan Duration { get; set; } = TimeSpan.Zero;
    public bool Fails { get; set; }

    public int NextCost() => Cost();
    public SimulatedRun NextRun() => new(Duration, Fails);

    public void Reset()
    {
        Cost = RandomCost;
        Duration = TimeSpan.Zero;
        Fails = false;
    }

    private static int RandomCost() => Random.Shared.Next(CreditRules.MinTaskCost, CreditRules.MaxTaskCost + 1);
}
