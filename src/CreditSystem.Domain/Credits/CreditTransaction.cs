namespace CreditSystem.Domain.Credits;

public enum CreditTransactionType
{
    SignupBonus = 1,
    ScheduledGrant = 2,
    TaskCharge = 3,
}

// Append-only ledger entry. IdempotencyKey is unique in the database, so recording
// the same business event twice (same task charge, same grant period) fails there.
public sealed class CreditTransaction
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public CreditTransactionType Type { get; private set; }
    public int Amount { get; private set; } // negative for charges
    public int BalanceAfter { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public Guid? TaskId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CreditTransaction() { } // EF Core

    public static CreditTransaction SignupBonus(Guid userId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = CreditTransactionType.SignupBonus,
        Amount = CreditRules.StartingCredits,
        BalanceAfter = CreditRules.StartingCredits,
        IdempotencyKey = Keys.Signup(userId),
        CreatedAt = now,
    };

    public static CreditTransaction TaskCharge(Guid userId, Guid taskId, int cost, int balanceAfter, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = CreditTransactionType.TaskCharge,
        Amount = -cost,
        BalanceAfter = balanceAfter,
        IdempotencyKey = Keys.TaskCharge(taskId),
        TaskId = taskId,
        CreatedAt = now,
    };

    // `period` is the grant's sequence number since registration (1 = day 3, 2 = day 6, ...).
    public static CreditTransaction ScheduledGrant(Guid userId, int period, int balanceAfter, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = CreditTransactionType.ScheduledGrant,
        Amount = CreditRules.GrantAmount,
        BalanceAfter = balanceAfter,
        IdempotencyKey = Keys.Grant(userId, period),
        CreatedAt = now,
    };

    public static class Keys
    {
        public static string Signup(Guid userId) => $"signup:{userId:N}";
        public static string Grant(Guid userId, int period) => $"grant:{userId:N}:{period}";
        public static string TaskCharge(Guid taskId) => $"task-charge:{taskId:N}";
    }
}
