using CreditSystem.Domain.Tasks;
using CreditSystem.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CreditSystem.Infrastructure.Persistence.Configurations;

internal sealed class WorkTaskConfiguration : IEntityTypeConfiguration<WorkTask>
{
    public void Configure(EntityTypeBuilder<WorkTask> builder)
    {
        builder.ToTable("tasks");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(t => t.Name).HasMaxLength(TaskRules.MaxNameLength).IsRequired();
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(t => t.FailureReason).HasMaxLength(256);

        builder.HasIndex(t => new { t.UserId, t.CreatedAt });

        // Only Running rows are ever scanned by the reaper, so index just those.
        builder.HasIndex(t => t.LeaseExpiresAt).HasFilter("status = 'Running'");
    }
}
