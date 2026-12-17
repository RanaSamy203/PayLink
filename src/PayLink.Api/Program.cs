using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PayLink.Api;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;
using PayLink.Api.Modules.Catalog;
using PayLink.Api.Modules.Finance;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.Payments;
using PayLink.Api.Modules.Payments.Ports;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");


// Biller Adapter

builder.Services.AddHttpClient<ElectroCoAdapter>();
builder.Services.AddHttpClient<AquaCoAdapter>();
builder.Services.AddHttpClient<TopUpNetAdapter>();
builder.Services.AddBillerIntegration(builder.Configuration);
builder.Services.Configure<PaymentOptions>(builder.Configuration.GetSection("Payments"));
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<ICustomerContacts, DefaultCustomerContacts>();
builder.Services.AddScoped<IRefundWallet, UnavailableRefundWallet>();
builder.Services.AddHostedService<PaymentRetryService>();
builder.Services.AddHostedService<PaymentReconciliationSubscriber>();
builder.Services.AddHostedService<PaymentAuditSubscriber>();

// Register services BEFORE Build()
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");
builder.Services.AddEventBus(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddFinanceModule(builder.Configuration);

// Payments uses the same database as the other modules ("Default" connection string).
// The fallback keeps the old local setting for a machine that has no ConnectionStrings:Default.
builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseSqlServer(connectionString ?? "Server=localhost;Database=paylink_tmp;Trusted_Connection=True;TrustServerCertificate=True"));

var app = builder.Build();

// Catalog runs first: it creates the database if it does not exist. Then Finance and the Payments EF migrations are applied.
await app.MigrateCatalogAsync();
await app.MigrateFinanceAsync();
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
app.MapFinanceEndpoints();
app.MapPaymentEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapDevEventEndpoints();
}

app.Run();

public partial class Program
{
}