using Microsoft.Extensions.DependencyInjection;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration;

public static class BillerIntegrationModule
{
    public static IServiceCollection AddBillerIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<BillerOptions>(configuration.GetSection("Billers"));
        services.AddHttpClient<ElectroCoAdapter>();
        services.AddHttpClient<AquaCoAdapter>();
        services.AddHttpClient<TopUpNetAdapter>();
        services.AddScoped<IBillerAdapter>(provider => provider.GetRequiredService<ElectroCoAdapter>());
        services.AddScoped<IBillerAdapter>(provider => provider.GetRequiredService<AquaCoAdapter>());
        services.AddScoped<IBillerAdapter>(provider => provider.GetRequiredService<TopUpNetAdapter>());
        services.AddScoped<IBillerAdapterFactory, BillerAdapterFactory>();
        return services;
    }
}
