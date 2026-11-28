namespace CreditSystem.Domain.Credits;

// Balance mirrors SUM(amount) of the user's ledger entries. After creation it is only
// changed by conditional UPDATE statements in the database, never by loading this
// entity, mutating it and saving it back, which would lose concurrent updates.
public sealed class CreditAccount
{
    public Guid UserId { get; private set; }
    public int Balance { get; private set; }
    public int GrantsApplied { get; private set; }
    public DateTimeOffset NextGrantAt { get; private set; }

    private CreditAccount() { } // EF Core

    public static CreditAccount Open(Guid userId, DateTimeOffset registeredAt) => new()
    {
        UserId = userId,
        Balance = CreditRules.StartingCredits,
        GrantsApplied = 0,
        NextGrantAt = registeredAt + CreditRules.GrantInterval,
    };
}
