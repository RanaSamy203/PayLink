using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayLink.Contracts;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Api.Modules.Finance;

public static class FinanceModule
{
    private const string MigrationPrefix = "PayLink.Api.Modules.Finance.Migrations.";

    public static IServiceCollection AddFinanceModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? "Server=localhost,1433;Database=PayLink;User Id=sa;Password=not-configured;TrustServerCertificate=True";
        services.AddDbContext<FinanceDbContext>(options => options.UseSqlServer(connectionString));
        services.Configure<FinanceOptions>(configuration.GetSection("Finance"));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<WalletService>();
        services.AddScoped<IWallet>(p => p.GetRequiredService<WalletService>());
        services.AddScoped<IFeeCalculator, FeeCalculator>();
        services.AddScoped<AuditLogRepository>();
        services.AddHostedService<AuditLogSubscriber>();
        return services;
    }

    public static async Task MigrateFinanceAsync(this WebApplication app)
    {
        var connectionString = app.Configuration.GetConnectionString("Default");
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            await DatabaseMigrator.MigrateAsync(connectionString, typeof(FinanceModule).Assembly, "finance", MigrationPrefix, app.Logger);
        }
    }
}
