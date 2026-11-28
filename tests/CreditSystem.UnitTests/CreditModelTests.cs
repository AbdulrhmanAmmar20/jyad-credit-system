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

    [Theory]
    [InlineData(0, 0)]          // registration
    [InlineData(71.99, 0)]      // just under 3 days
    [InlineData(72, 1)]         // exactly 3 days
    [InlineData(143.99, 1)]
    [InlineData(144, 2)]        // 6 days
    [InlineData(217, 3)]        // a little over 9 days: three grants owed after downtime
    public void Grants_come_due_every_three_days_from_registration(double hoursSinceRegistration, int expectedDue)
    {
        var account = CreditAccount.Open(Guid.NewGuid(), Now);

        Assert.Equal(expectedDue, account.GrantsDueBy(Now.AddHours(hoursSinceRegistration)));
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
