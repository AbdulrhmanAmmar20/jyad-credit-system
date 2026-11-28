using CreditSystem.Domain.Tasks;

namespace CreditSystem.UnitTests;

public sealed class WorkTaskTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_task_is_pending_with_no_cost()
    {
        var task = WorkTask.Create(Guid.NewGuid(), "work", Now);

        Assert.Equal(WorkTaskStatus.Pending, task.Status);
        Assert.Null(task.Cost);
        Assert.False(task.HasBeenExecuted);
    }

    [Fact]
    public void Starting_records_cost_and_lease()
    {
        var task = WorkTask.Create(Guid.NewGuid(), "work", Now);

        task.Start(cost: 5, Now, leaseExpiresAt: Now.AddMinutes(1));

        Assert.Equal(WorkTaskStatus.Running, task.Status);
        Assert.Equal(5, task.Cost);
        Assert.Equal(Now, task.StartedAt);
        Assert.Equal(Now.AddMinutes(1), task.LeaseExpiresAt);
    }

    [Fact]
    public void A_task_cannot_be_started_twice()
    {
        var task = WorkTask.Create(Guid.NewGuid(), "work", Now);
        task.Start(5, Now, Now.AddMinutes(1));

        Assert.Throws<InvalidOperationException>(() => task.Start(5, Now, Now.AddMinutes(1)));
    }

    [Fact]
    public void A_rejected_task_is_final()
    {
        var task = WorkTask.Create(Guid.NewGuid(), "work", Now);
        task.Reject(15, Now);

        Assert.Equal(WorkTaskStatus.Rejected, task.Status);
        Assert.Equal(Now, task.CompletedAt);
        Assert.Throws<InvalidOperationException>(() => task.Start(15, Now, Now.AddMinutes(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(-3)]
    public void Cost_outside_1_to_15_is_refused(int cost)
    {
        var task = WorkTask.Create(Guid.NewGuid(), "work", Now);

        Assert.Throws<ArgumentOutOfRangeException>(() => task.Start(cost, Now, Now.AddMinutes(1)));
    }
}
