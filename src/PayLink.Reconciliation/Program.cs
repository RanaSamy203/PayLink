using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;
using PayLink.Reconciliation;
using PayLink.Reconciliation.Persistence;
using PayLink.Reconciliation.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");

builder.Services.Configure<ReconciliationOptions>(builder.Configuration.GetSection("Reconciliation"));
builder.Services.AddDbContext<ReconciliationDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddEventBus(builder.Configuration);

builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddScoped<PaymentProjectionService>();
builder.Services.AddSingleton<SettlementFolderScanner>();
builder.Services.AddHostedService<PaymentProjectionSubscriber>();
builder.Services.AddHostedService<NightlyReconciliationService>();

var app = builder.Build();

await DatabaseMigrator.MigrateAsync(connectionString, typeof(Program).Assembly, "reconciliation", "PayLink.Reconciliation.Migrations.", app.Logger);

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/", () => "PayLink Reconciliation");
app.MapHealthChecks("/health");
app.MapReconciliationEndpoints();

app.Run();

public partial class Program
{
}
