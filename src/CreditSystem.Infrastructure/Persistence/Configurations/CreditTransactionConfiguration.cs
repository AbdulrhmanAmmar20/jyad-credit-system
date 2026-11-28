using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Tasks;
using CreditSystem.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CreditSystem.Infrastructure.Persistence.Configurations;

internal sealed class CreditTransactionConfiguration : IEntityTypeConfiguration<CreditTransaction>
{
    public void Configure(EntityTypeBuilder<CreditTransaction> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<WorkTask>()
            .WithMany()
            .HasForeignKey(t => t.TaskId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(t => t.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(t => t.IdempotencyKey).HasMaxLength(128).IsRequired();

        builder.HasIndex(t => t.IdempotencyKey).IsUnique();
        builder.HasIndex(t => new { t.UserId, t.CreatedAt });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_credit_transactions_amount_non_zero", "amount <> 0");
            t.HasCheckConstraint("ck_credit_transactions_balance_after_non_negative", "balance_after >= 0");
        });
    }
}
