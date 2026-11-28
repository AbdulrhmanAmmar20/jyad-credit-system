using CreditSystem.Domain.Credits;

namespace CreditSystem.UnitTests;

public sealed class CreditModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_account_starts_with_500_and_first_grant_three_days_out()
    {
        var account = CreditAccount.Open(Guid.NewGuid(), Now);

        Assert.Equal(500, account.Balance);
        Assert.Equal(0, account.GrantsApplied);
        Assert.Equal(Now.AddDays(3), account.NextGrantAt);
    }

    [Fact]
    public void Task_charge_is_a_negative_entry_keyed_by_task()
    {
        var userId = Guid.NewGuid();
        var taskId = Guid.NewGuid();

        var entry = CreditTransaction.TaskCharge(userId, taskId, cost: 8, balanceAfter: 492, Now);

        Assert.Equal(-8, entry.Amount);
        Assert.Equal(taskId, entry.TaskId);
        Assert.Equal(CreditTransaction.Keys.TaskCharge(taskId), entry.IdempotencyKey);
    }

    [Fact]
    public void Idempotency_keys_differ_per_event()
    {
        var id = Guid.NewGuid();

        var keys = new[]
        {
            CreditTransaction.Keys.Signup(id),
            CreditTransaction.Keys.TaskCharge(id),
            CreditTransaction.Keys.Grant(id, 1),
            CreditTransaction.Keys.Grant(id, 2),
        };

        Assert.Equal(keys.Length, keys.Distinct().Count());
    }
}
