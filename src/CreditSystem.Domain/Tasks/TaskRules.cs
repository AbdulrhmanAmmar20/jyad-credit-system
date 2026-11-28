namespace CreditSystem.Domain.Tasks;

public static class TaskRules
{
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(40);

    public const int MaxNameLength = 200;
}
