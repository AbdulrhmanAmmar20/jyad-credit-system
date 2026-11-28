using System.Security.Claims;
using CreditSystem.Api.Auth;
using CreditSystem.Domain.Credits;
using CreditSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.Api.Me;

public sealed record MeResponse(Guid Id, string Email, DateTimeOffset RegisteredAt, int Balance);
public sealed record CreditsResponse(int Balance, int GrantsApplied, DateTimeOffset NextGrantAt);

public sealed record CreditTransactionResponse(
    Guid Id,
    CreditTransactionType Type,
    int Amount,
    int BalanceAfter,
    Guid? TaskId,
    DateTimeOffset CreatedAt);

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        // The user id always comes from the token, never from the request.
        var group = app.MapGroup("/me")
            .WithTags("Me")
            .RequireAuthorization();

        group.MapGet("", GetProfile).Produces<MeResponse>();
        group.MapGet("/credits", GetCredits).Produces<CreditsResponse>();
        group.MapGet("/credits/transactions", GetTransactions).Produces<CreditTransactionResponse[]>();

        return app;
    }

    private static async Task<IResult> GetProfile(ClaimsPrincipal principal, CreditDbContext db, CancellationToken ct)
    {
        var userId = principal.GetUserId();

        var me = await (
                from u in db.Users
                join a in db.CreditAccounts on u.Id equals a.UserId
                where u.Id == userId
                select new MeResponse(u.Id, u.Email, u.RegisteredAt, a.Balance))
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);

        return me is null ? Results.NotFound() : Results.Ok(me);
    }

    private static async Task<IResult> GetCredits(ClaimsPrincipal principal, CreditDbContext db, CancellationToken ct)
    {
        var userId = principal.GetUserId();

        var credits = await db.CreditAccounts
            .AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => new CreditsResponse(a.Balance, a.GrantsApplied, a.NextGrantAt))
            .SingleOrDefaultAsync(ct);

        return credits is null ? Results.NotFound() : Results.Ok(credits);
    }

    private static async Task<IResult> GetTransactions(
        ClaimsPrincipal principal,
        CreditDbContext db,
        CancellationToken ct,
        int limit = 50)
    {
        var userId = principal.GetUserId();

        var entries = await db.CreditTransactions
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(t => new CreditTransactionResponse(t.Id, t.Type, t.Amount, t.BalanceAfter, t.TaskId, t.CreatedAt))
            .ToListAsync(ct);

        return Results.Ok(entries);
    }
}
