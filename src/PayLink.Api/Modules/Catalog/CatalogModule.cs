using Microsoft.EntityFrameworkCore;
using PayLink.Contracts;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Api.Modules.Catalog;

public static class CatalogModule
{
    private const string MigrationPrefix = "PayLink.Api.Modules.Catalog.Migrations.";

    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? "Server=localhost,1433;Database=PayLink;User Id=sa;Password=not-configured;TrustServerCertificate=True";

        services.AddDbContext<CatalogDbContext>(options => options.UseSqlServer(connectionString));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IBillerCatalog, CatalogQueries>();
        services.AddScoped<CatalogAdminService>();
        return services;
    }

    /// <summary>Creates the database if needed and applies the catalog migration scripts (billers, services, input fields, seed data).</summary>
    public static async Task MigrateCatalogAsync(this WebApplication app)
    {
        var connectionString = app.Configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            app.Logger.LogWarning("No ConnectionStrings:Default is configured, so the catalog migrations were skipped.");
            return;
        }

        await DatabaseMigrator.MigrateAsync(connectionString, typeof(CatalogModule).Assembly, "catalog", MigrationPrefix, app.Logger);
    }
}
