using CreditSystem.Domain.Credits;
using CreditSystem.Domain.Tasks;
using CreditSystem.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.Infrastructure.Persistence;

public sealed class CreditDbContext(DbContextOptions<CreditDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<CreditAccount> CreditAccounts => Set<CreditAccount>();
    public DbSet<CreditTransaction> CreditTransactions => Set<CreditTransaction>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CreditDbContext).Assembly);
}
