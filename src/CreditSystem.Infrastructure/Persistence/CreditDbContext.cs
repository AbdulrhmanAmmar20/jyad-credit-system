using Microsoft.EntityFrameworkCore;

namespace CreditSystem.Infrastructure.Persistence;

public sealed class CreditDbContext(DbContextOptions<CreditDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CreditDbContext).Assembly);
}
