using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using PayLink.Api;
using PayLink.Api.Modules.Catalog;
using PayLink.Api.Modules.Finance;
using PayLink.Api.Modules.Payments;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Billers;
using PayLink.Billers.Contracts;
using PayLink.Billers.TopUpNet;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Infrastructure.Messaging;
using PayLink.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");

// Biller Adapters (Part B)
builder.Services.AddPayLinkBillers(builder.Configuration);
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<IBillerOutcomeSink>(sp => sp.GetRequiredService<PaymentService>());

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(
                "http://localhost:5173",
                "http://127.0.0.1:5173",
                "http://localhost:3000",
                "http://127.0.0.1:3000")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "PayLink.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();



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
    options
        .UseSqlServer(connectionString ?? "Server=localhost;Database=paylink_tmp;Trusted_Connection=True;TrustServerCertificate=True")
        .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
builder.Services.AddScoped<PaymentService>();

var app = builder.Build();

// Catalog runs first: it creates the database if it does not exist. Then Finance and the Payments EF migrations are applied.
await app.MigrateCatalogAsync();
await app.MigrateFinanceAsync();
if (!string.IsNullOrWhiteSpace(connectionString))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
}

app.UseCors("Frontend");
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "Hello World!");
app.MapHealthChecks("/health");
app.MapCatalogEndpoints();
app.MapFinanceEndpoints();
app.MapPaymentEndpoints();
app.MapCustomerEndpoints();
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