using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PayLink.Api;
using PayLink.Api.Modules.Catalog;
using PayLink.Api.Modules.Finance;
using PayLink.Api.Modules.Payments;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Billers;
using PayLink.Billers.Contracts;
using PayLink.Billers.TopUpNet;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");

// Biller Adapters (Part B)
builder.Services.AddPayLinkBillers(builder.Configuration);
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<IBillerOutcomeSink>(sp => sp.GetRequiredService<PaymentService>());

// Register services BEFORE Build()
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sqlserver");
builder.Services.AddEventBus(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddFinanceModule(builder.Configuration);

builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseSqlServer(connectionString ?? "Server=localhost;Database=paylink_tmp;Trusted_Connection=True;TrustServerCertificate=True"));

var app = builder.Build();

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
app.MapPost("/api/callbacks/topupnet", async (HttpRequest http, TopUpNetCallbackHandler handler, CancellationToken ct) =>
{
    using var reader = new StreamReader(http.Body);
    var body = await reader.ReadToEndAsync(ct);
    var sig = http.Headers["X-TopUpNet-Signature"].ToString();
    var res = await handler.HandleAsync(body, sig, ct);
    return res == CallbackResult.InvalidSignature ? Results.Unauthorized() : Results.Ok(new { result = res.ToString() });
});

if (app.Environment.IsDevelopment())
{
    app.MapDevEventEndpoints();
}

app.Run();

public partial class Program
{
}
