using CreditSystem.Domain.Credits;
using CreditSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CreditSystem.Infrastructure.Credits;

// Applies scheduled grants. All schedule state (GrantsApplied, NextGrantAt) lives in the
// account row and changes in the same transaction as the ledger entries, so a crash at any
// point either leaves a grant fully applied or not applied at all. The next run picks up
// exactly where the last committed one stopped.
public sealed class GrantService(CreditDbContext db, IOptions<GrantOptions> options)
{
    public async Task<int> ApplyDueGrantsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            var (accounts, grants) = await ApplyBatchAsync(now, ct);
            total += grants;

            if (accounts < options.Value.BatchSize)
            {
                return total;
            }
        }
    }

    private async Task<(int Accounts, int Grants)> ApplyBatchAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // SKIP LOCKED: if another scheduler instance (or an in-flight task charge) holds an
        // account, skip it instead of waiting. Concurrent schedulers therefore work on
        // disjoint accounts, and a skipped account is simply picked up on the next tick.
        var due = await db.CreditAccounts
            .FromSql($"""
                SELECT * FROM credit_accounts
                WHERE next_grant_at <= {now}
                ORDER BY next_grant_at
                LIMIT {options.Value.BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .AsNoTracking()
            .ToListAsync(ct);

        var grants = 0;
        foreach (var account in due)
        {
            var count = account.GrantsDueBy(now);

            // The row is locked, so account.Balance is current and stays that way until commit.
            var balance = account.Balance;
            for (var period = account.GrantsApplied + 1; period <= account.GrantsApplied + count; period++)
            {
                balance += CreditRules.GrantAmount;
                db.CreditTransactions.Add(CreditTransaction.ScheduledGrant(account.UserId, period, balance, now));
            }
            await db.SaveChangesAsync(ct);

            var nextGrantAt = account.NextGrantAt + count * CreditRules.GrantInterval;
            var updated = await db.CreditAccounts
                .Where(a => a.UserId == account.UserId && a.GrantsApplied == account.GrantsApplied)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Balance, a => a.Balance + count * CreditRules.GrantAmount)
                    .SetProperty(a => a.GrantsApplied, a => a.GrantsApplied + count)
                    .SetProperty(a => a.NextGrantAt, nextGrantAt), ct);

            if (updated != 1)
            {
                throw new InvalidOperationException($"Grant schedule for account {account.UserId} changed while locked.");
            }

            grants += count;
        }

        await transaction.CommitAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
        return (due.Count, grants);
    }
}
