using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;
using PayLink.Notifications;
using PayLink.Notifications.Domain;
using PayLink.Notifications.Persistence;
using PayLink.Notifications.Providers;
using PayLink.Notifications.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");

builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection("Notifications"));
builder.Services.AddDbContext<NotificationsDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddEventBus(builder.Configuration);

builder.Services.AddSingleton<ProviderSwitch>();
foreach (var channel in Enum.GetValues<NotificationChannel>())
{
    var captured = channel;
    builder.Services.AddSingleton<INotificationProvider>(sp => new MockNotificationProvider(
        captured,
        sp.GetRequiredService<ProviderSwitch>(),
        sp.GetRequiredService<ILogger<MockNotificationProvider>>()));
}

builder.Services.AddScoped<NotificationService>();
builder.Services.AddHostedService<PaymentEventSubscriber>();
builder.Services.AddHostedService<NotificationRetryService>();

var app = builder.Build();

await DatabaseMigrator.MigrateAsync(connectionString, typeof(Program).Assembly, "notifications", "PayLink.Notifications.Migrations.", app.Logger);

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/", () => "PayLink Notifications");
app.MapHealthChecks("/health");
app.MapNotificationEndpoints();

app.Run();

public partial class Program
{
}
