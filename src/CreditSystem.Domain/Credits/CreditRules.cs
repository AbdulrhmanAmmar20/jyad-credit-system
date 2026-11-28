namespace CreditSystem.Domain.Credits;

public static class CreditRules
{
    public const int StartingCredits = 500;

    public const int GrantAmount = 10;

    // Measured from each user's registration time, not a global clock tick.
    public static readonly TimeSpan GrantInterval = TimeSpan.FromDays(3);

    public const int MinTaskCost = 1;
    public const int MaxTaskCost = 15;
}
