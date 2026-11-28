using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CreditSystem.Infrastructure.Persistence.Configurations;

internal sealed class CreditAccountConfiguration : IEntityTypeConfiguration<CreditAccount>
{
    public void Configure(EntityTypeBuilder<CreditAccount> builder)
    {
        builder.HasKey(a => a.UserId);

        builder.HasOne<User>()
            .WithOne()
            .HasForeignKey<CreditAccount>(a => a.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Backstop for the conditional debit: the database itself refuses a negative balance.
        builder.ToTable(t => t.HasCheckConstraint("ck_credit_accounts_balance_non_negative", "balance >= 0"));

        builder.HasIndex(a => a.NextGrantAt);
    }
}
