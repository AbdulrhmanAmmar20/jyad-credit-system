using System.ComponentModel.DataAnnotations;

namespace CreditSystem.Infrastructure.Tasks;

public sealed class TaskExecutionOptions
{
    public const string SectionName = "TaskExecution";

    // Probability that a started task fails part-way through.
    [Range(0d, 1d)] public double FailureRate { get; init; } = 0.1;

    [Range(1, 10_000)] public int MaxConcurrentExecutions { get; init; } = 200;

    // Extra time past the maximum task duration before a Running task counts as abandoned.
    public TimeSpan LeaseGrace { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan ReaperInterval { get; init; } = TimeSpan.FromSeconds(30);
}
