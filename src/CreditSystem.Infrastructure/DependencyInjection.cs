using CreditSystem.Infrastructure.Credits;
using CreditSystem.Infrastructure.Persistence;
using CreditSystem.Infrastructure.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CreditSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<CreditDbContext>(options => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()); // keeps hand-written SQL readable

        services.AddSingleton<ITaskSimulation, RandomTaskSimulation>();
        services.AddSingleton<TaskExecutionQueue>();
        services.AddScoped<TaskExecutionService>();
        services.AddHostedService<TaskExecutionWorker>();
        services.AddHostedService<AbandonedTaskReaper>();

        services.AddScoped<GrantService>();
        services.AddHostedService<GrantScheduler>();

        return services;
    }
}
