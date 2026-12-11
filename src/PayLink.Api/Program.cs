using Microsoft.EntityFrameworkCore;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Register services BEFORE Build()
builder.Services.AddDbContext<PaymentDbContext>(o =>
    o.UseSqlServer("Server=localhost;Database=paylink_tmp;Trusted_Connection=True;TrustServerCertificate=True"));

var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();