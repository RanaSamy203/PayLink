using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PayLink.Api;
using PayLink.Api.Modules.Catalog;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");


// Biller Adapter

builder.Services.AddHttpClient<ElectroCoAdapter>();
builder.Services.AddHttpClient<AquaCoAdapter>();
builder.Services.AddHttpClient<TopUpNetAdapter>();
builder.Services.AddScoped<BillerAdapterFactory>();

// Register services BEFORE Build()
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");
builder.Services.AddEventBus(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);

// Payments uses the same database as the other modules ("Default" connection string).
// The fallback keeps the old local setting for a machine that has no ConnectionStrings:Default.
builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseSqlServer(connectionString ?? "Server=localhost;Database=paylink_tmp;Trusted_Connection=True;TrustServerCertificate=True"));

var app = builder.Build();

// Catalog runs first: it creates the database if it does not exist. Then the Payments EF migrations are applied.
await app.MigrateCatalogAsync();
if (!string.IsNullOrWhiteSpace(connectionString))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
}

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/", () => "Hello World!");
app.MapHealthChecks("/health");
app.MapCatalogEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapDevEventEndpoints();
}

app.Run();

public partial class Program
{
}
