using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Tasks;
using CreditSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Tasks;

public enum StartOutcome
{
    NotFound,
    Started,
    Rejected,
    AlreadyExecuted,
}

public sealed record StartResult(StartOutcome Outcome, WorkTask? Task);

public sealed class TaskExecutionService(
    CreditDbContext db,
    ITaskSimulation simulation,
    TaskExecutionQueue queue,
    IOptions<TaskExecutionOptions> options,
    TimeProvider clock)
{
    public async Task<StartResult> StartAsync(Guid userId, Guid taskId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Locks the task row until commit. A concurrent or retried execute call for the same
        // task waits here, then reads the status the first call committed and stops.
        // Filtering on user_id means another user's task id behaves exactly like a missing one.
        var task = (await db.Tasks
                .FromSql($"SELECT * FROM tasks WHERE id = {taskId} AND user_id = {userId} FOR UPDATE")
                .ToListAsync(ct))
            .SingleOrDefault();

        if (task is null)
        {
            return new StartResult(StartOutcome.NotFound, null);
        }

        if (task.HasBeenExecuted)
        {
            return new StartResult(StartOutcome.AlreadyExecuted, task);
        }

        var now = clock.GetUtcNow();
        var cost = simulation.NextCost();

        // Check and deduct in one statement. If two transactions race for the same account,
        // PostgreSQL makes the second wait and then re-checks "balance >= cost" against the
        // balance the first one left, so the balance can never be driven below zero.
        var debited = await db.CreditAccounts
            .Where(a => a.UserId == userId && a.Balance >= cost)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Balance, a => a.Balance - cost), ct);

        if (debited == 0)
        {
            task.Reject(cost, now);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(CancellationToken.None);
            return new StartResult(StartOutcome.Rejected, task);
        }

        // We hold the account row lock from the UPDATE above, so nobody can change it before we read it.
        var balanceAfter = await db.CreditAccounts
            .Where(a => a.UserId == userId)
            .Select(a => a.Balance)
            .SingleAsync(ct);

        task.Start(cost, now, leaseExpiresAt: now + TaskRules.MaxDuration + options.Value.LeaseGrace);

        // Unique idempotency key: if a second charge for this task were ever attempted, this insert
        // would fail and roll back the whole transaction, debit included.
        db.CreditTransactions.Add(CreditTransaction.TaskCharge(userId, task.Id, cost, balanceAfter, now));

        await db.SaveChangesAsync(ct);

        // Not cancellable: once we've reached commit, a client disconnect must not abort it halfway.
        await transaction.CommitAsync(CancellationToken.None);

        queue.Enqueue(task.Id);
        return new StartResult(StartOutcome.Started, task);
    }

    public async Task CompleteAsync(Guid taskId, bool failed, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var status = failed ? WorkTaskStatus.Failed : WorkTaskStatus.Succeeded;
        var reason = failed ? WorkTask.SimulatedFailureReason : null;

        // "status = Running" guard: if the reaper already failed this task, the late result is dropped.
        await db.Tasks
            .Where(t => t.Id == taskId && t.Status == WorkTaskStatus.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, status)
                .SetProperty(t => t.CompletedAt, now)
                .SetProperty(t => t.FailureReason, reason), ct);
    }

    // Credits stay deducted: an abandoned task is a failed task, and failed tasks are not refunded.
    public Task<int> FailAbandonedAsync(DateTimeOffset now, CancellationToken ct) =>
        db.Tasks
            .Where(t => t.Status == WorkTaskStatus.Running && t.LeaseExpiresAt < now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, WorkTaskStatus.Failed)
                .SetProperty(t => t.CompletedAt, now)
                .SetProperty(t => t.FailureReason, WorkTask.AbandonedFailureReason), ct);
}
