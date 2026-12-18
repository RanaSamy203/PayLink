using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PayLink.Billers.AquaCo;
using PayLink.Billers.Contracts;
using PayLink.Billers.ElectroCo;
using PayLink.Billers.Factory;
using PayLink.Billers.NetCo;
using PayLink.Billers.TopUpNet;

namespace PayLink.Billers;

public static class ServiceCollectionExtensions
{
    /// <summary>In Program.cs: builder.Services.AddPayLinkBillers(builder.Configuration);
    /// Part A must also register IBillerOutcomeSink.</summary>
    public static IServiceCollection AddPayLinkBillers(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<BillersOptions>(config.GetSection("Billers"));

        // Timeouts are enforced by our own token (10 s rule), so the HttpClient timeout is disabled.
        services.AddHttpClient<ElectroCoAdapter>((sp, c) =>
        {
            c.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BillersOptions>>().Value.ElectroCo.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHttpClient<AquaCoAdapter>((sp, c) =>
        {
            c.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BillersOptions>>().Value.AquaCo.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHttpClient<TopUpNetAdapter>((sp, c) =>
        {
            c.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BillersOptions>>().Value.TopUpNet.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        });

        services.AddSingleton<ICallbackDeduplicator, InMemoryCallbackDeduplicator>();
        services.AddSingleton<INetCoBatchQueue, InMemoryNetCoBatchQueue>();
        services.AddTransient<NetCoAdapter>();

        // One line per biller. A new biller adds one line here and nothing else.
        services.AddTransient<IBillerAdapter>(sp => sp.GetRequiredService<ElectroCoAdapter>());
        services.AddTransient<IBillerAdapter>(sp => sp.GetRequiredService<AquaCoAdapter>());
        services.AddTransient<IBillerAdapter>(sp => sp.GetRequiredService<TopUpNetAdapter>());
        services.AddTransient<IBillerAdapter>(sp => sp.GetRequiredService<NetCoAdapter>());

        services.AddScoped<IBillerAdapterFactory, BillerAdapterFactory>();
        services.AddScoped<TopUpNetCallbackHandler>();
        services.AddScoped<NetCoBatchProcessor>();
        return services;
    }
}
