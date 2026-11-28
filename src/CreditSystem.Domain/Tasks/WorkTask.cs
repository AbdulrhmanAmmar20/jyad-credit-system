using CreditSystem.Domain.Credits;

namespace CreditSystem.Domain.Tasks;

public enum WorkTaskStatus
{
    Pending = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
    Rejected = 5,
}

// Named WorkTask to stay clear of System.Threading.Tasks.Task.
//
// Pending -> Rejected                 (not enough credits, nothing charged)
// Pending -> Running -> Succeeded     (charged)
//                    -> Failed        (charged, never refunded)
public sealed class WorkTask
{
    public const string SimulatedFailureReason = "Task failed during execution.";
    public const string AbandonedFailureReason = "Execution was interrupted and did not finish within its lease.";

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Name { get; private set; } = null!;
    public WorkTaskStatus Status { get; private set; }

    // Decided when execution starts. For a rejected task this is the price it could not pay.
    public int? Cost { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    // If a Running task is still Running after this, the process that ran it is gone.
    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public string? FailureReason { get; private set; }

    private WorkTask() { } // EF Core

    public static WorkTask Create(Guid userId, string name, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Name = name,
        Status = WorkTaskStatus.Pending,
        CreatedAt = now,
    };

    public bool HasBeenExecuted => Status != WorkTaskStatus.Pending;

    public void Start(int cost, DateTimeOffset now, DateTimeOffset leaseExpiresAt)
    {
        EnsurePending();
        EnsureValidCost(cost);
        Status = WorkTaskStatus.Running;
        Cost = cost;
        StartedAt = now;
        LeaseExpiresAt = leaseExpiresAt;
    }

    public void Reject(int cost, DateTimeOffset now)
    {
        EnsurePending();
        EnsureValidCost(cost);
        Status = WorkTaskStatus.Rejected;
        Cost = cost;
        CompletedAt = now;
    }

    private void EnsurePending()
    {
        if (Status != WorkTaskStatus.Pending)
        {
            throw new InvalidOperationException($"Task {Id} has already been executed (status {Status}).");
        }
    }

    private static void EnsureValidCost(int cost)
    {
        if (cost is < CreditRules.MinTaskCost or > CreditRules.MaxTaskCost)
        {
            throw new ArgumentOutOfRangeException(nameof(cost), cost,
                $"Cost must be between {CreditRules.MinTaskCost} and {CreditRules.MaxTaskCost}.");
        }
    }
}
