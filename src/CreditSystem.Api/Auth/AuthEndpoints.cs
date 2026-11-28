using System.Net.Mail;
using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Users;
using CreditSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.Api.Auth;

public sealed record RegisterRequest(string? Email, string? Password);
public sealed record RegisterResponse(Guid Id, string Email, int Balance, DateTimeOffset RegisteredAt);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record LoginResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 128;
    private const int MaxEmailLength = 254;

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth")
            .WithTags("Auth")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/register", Register)
            .Produces<RegisterResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", Login)
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        CreditDbContext db,
        PasswordHashing passwords,
        TimeProvider clock,
        CancellationToken ct)
    {
        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var now = clock.GetUtcNow();
        var user = User.Register(request.Email!, passwords.Hash(request.Password!), now);

        // One SaveChanges = one transaction: the user never exists without the account and signup entry.
        db.Users.Add(user);
        db.CreditAccounts.Add(CreditAccount.Open(user.Id, now));
        db.CreditTransactions.Add(CreditTransaction.SignupBonus(user.Id, now));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Email is already registered.");
        }

        return Results.Created("/me", new RegisterResponse(user.Id, user.Email, CreditRules.StartingCredits, user.RegisteredAt));
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        CreditDbContext db,
        PasswordHashing passwords,
        TokenService tokens,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return InvalidCredentials();
        }

        var email = User.NormalizeEmail(request.Email);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);

        if (user is null)
        {
            passwords.VerifyAgainstDummy(request.Password);
            return InvalidCredentials();
        }

        if (!passwords.Verify(user.PasswordHash, request.Password))
        {
            return InvalidCredentials();
        }

        var token = tokens.Issue(user);
        return Results.Ok(new LoginResponse(token.AccessToken, "Bearer", token.ExpiresAt));
    }

    // Identical for unknown email and wrong password.
    private static IResult InvalidCredentials() => Results.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Invalid email or password.");

    private static Dictionary<string, string[]> Validate(RegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        var email = request.Email?.Trim();
        if (string.IsNullOrEmpty(email)
            || email.Length > MaxEmailLength
            || !MailAddress.TryCreate(email, out var parsed)
            || parsed.Address != email)
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (request.Password is null
            || request.Password.Length < MinPasswordLength
            || request.Password.Length > MaxPasswordLength)
        {
            errors["password"] = [$"Password must be {MinPasswordLength}-{MaxPasswordLength} characters."];
        }

        return errors;
    }
}
