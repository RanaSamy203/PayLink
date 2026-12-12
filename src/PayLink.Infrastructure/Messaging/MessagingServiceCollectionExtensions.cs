using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayLink.Contracts;

namespace PayLink.Infrastructure.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Registers IEventBus. "Messaging:Provider" is "InMemory" (default) or "RabbitMq".
    /// </summary>
    public static IServiceCollection AddEventBus(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Messaging:Provider"] ?? "InMemory";

        if (provider.Equals("RabbitMq", StringComparison.OrdinalIgnoreCase))
        {
            services.Configure<RabbitMqOptions>(configuration.GetSection("Messaging:RabbitMq"));
            services.AddSingleton<IEventBus, RabbitMqEventBus>();
        }
        else
        {
            services.AddSingleton<IEventBus, InMemoryEventBus>();
        }

        return services;
    }
}
