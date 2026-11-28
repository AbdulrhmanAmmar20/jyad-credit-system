namespace CreditSystem.Domain.Users;

public sealed class User
{
    public Guid Id { get; private set; }
    public string Email { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public DateTimeOffset RegisteredAt { get; private set; }

    private User() { } // EF Core

    public static User Register(string email, string passwordHash, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Email = NormalizeEmail(email),
        PasswordHash = passwordHash,
        RegisteredAt = now,
    };

    // Stored normalized so the unique index is effectively case-insensitive.
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
