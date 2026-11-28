using System.ComponentModel.DataAnnotations;

namespace CreditSystem.Infrastructure.Credits;

public sealed class GrantOptions
{
    public const string SectionName = "Grants";

    // How often the scheduler looks for due grants. A grant is applied at most this late.
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMinutes(1);

    // Accounts handled per transaction. Keeps each transaction, and the row locks it holds, short.
    [Range(1, 10_000)] public int BatchSize { get; init; } = 500;
}
