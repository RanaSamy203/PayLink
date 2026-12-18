using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed record RegisterRequest(string FullName, string Email, string Phone, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record CustomerTopUpRequest(decimal Amount, string? IdempotencyKey);
public sealed record CustomerPaymentRequest(Guid ServiceId, string BillAccountRef, decimal Amount, string IdempotencyKey, Guid? AgentId = null, Guid? InquiryId = null, string? InquiryReference = null, bool SimulateFailure = false, bool SimulateAsync = false);

public static class CustomerAuthEndpoints
{
    public static RouteGroupBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/register", (RegisterRequest request, FinanceDbContext db, HttpContext http, CancellationToken ct) =>
            RegisterAsync(request, db, http, ct));
        auth.MapPost("/login", LoginAsync);
        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { success = true });
        });

        var customer = app.MapGroup("/api/customer").RequireAuthorization();
        customer.MapGet("/me", MeAsync);
        customer.MapGet("/dashboard", DashboardAsync);
        customer.MapGet("/ledger", LedgerAsync);
        customer.MapPost("/top-ups", TopUpAsync);
        customer.MapPost("/inquiry", CustomerInquiryAsync);
        customer.MapPost("/payments", CustomerPaymentAsync);
        customer.MapGet("/payments", CustomerPaymentsAsync);
        return customer;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        FinanceDbContext db,
        HttpContext http,
        CancellationToken ct)
    {
        var fullName = request.FullName?.Trim() ?? "";
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var phone = request.Phone?.Trim() ?? "";

        if (fullName.Length is 0 or > 200)
            return Results.BadRequest(new { error = "A valid full name is required." });
        if (email.Length is 0 or > 320 || !email.Contains('@'))
            return Results.BadRequest(new { error = "A valid email address is required." });
        if (phone.Length is 0 or > 20)
            return Results.BadRequest(new { error = "A valid phone number is required." });
        if (request.Password?.Length < 8)
            return Results.BadRequest(new { error = "Password must be at least 8 characters." });
        if (await db.Customers.AnyAsync(c => c.Phone == phone, ct))
            return Results.Conflict(new { error = "The phone number is already registered." });
        if (await db.CustomerCredentials.AnyAsync(c => c.Email == email, ct))
            return Results.Conflict(new { error = "The email address is already registered." });

        var wallet = new Wallet { Id = Guid.NewGuid(), Type = WalletType.Customer, Version = 0 };
        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            WalletId = wallet.Id,
            FullName = fullName,
            Phone = phone,
            VerificationLevel = VerificationLevel.Basic,
            Status = AccountStatus.Active
        };

        var password = request.Password ?? "";
        var (hash, salt) = HashPassword(password);
        var credential = new CustomerCredential
        {
            CustomerId = customer.Id,
            Email = email,
            PasswordHash = hash,
            PasswordSalt = salt,
            CreatedAt = DateTime.UtcNow
        };

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Wallets.Add(wallet);
            await db.SaveChangesAsync(ct);
            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            db.CustomerCredentials.Add(credential);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }

        await SignInAsync(http, customer, wallet, credential.Email);
        return Results.Ok(new
        {
            customerId = customer.Id,
            walletId = wallet.Id,
            fullName = customer.FullName,
            email = credential.Email,
            phone = customer.Phone
        });
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        FinanceDbContext db,
        HttpContext http,
        CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var credential = await db.CustomerCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Email == email, ct);
        if (credential is null || !VerifyPassword(request.Password ?? "", credential))
            return Results.Unauthorized();

        var customer = await db.Customers
            .AsNoTracking()
            .SingleAsync(c => c.Id == credential.CustomerId, ct);
        var wallet = await db.Wallets
            .AsNoTracking()
            .SingleAsync(w => w.Id == customer.WalletId, ct);
        await SignInAsync(http, customer, wallet, credential.Email);
        return Results.Ok(new
        {
            customerId = customer.Id,
            walletId = wallet.Id,
            fullName = customer.FullName,
            email = credential.Email,
            phone = customer.Phone
        });
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal user,
        FinanceDbContext db,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();
        var credential = await db.CustomerCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.CustomerId == customer.Id, ct);
        return Results.Ok(new
        {
            customerId = customer.Id,
            walletId = customer.WalletId,
            fullName = customer.FullName,
            email = credential?.Email,
            phone = customer.Phone,
            verificationLevel = customer.VerificationLevel.ToString(),
            status = customer.Status.ToString()
        });
    }

    private static async Task<IResult> DashboardAsync(
        ClaimsPrincipal user,
        FinanceDbContext db,
        PaymentDbContext payments,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();

        var entries = await db.LedgerEntries
            .AsNoTracking()
            .Where(e => e.WalletId == customer.WalletId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);
        var available = entries.Where(e => e.Bucket == Bucket.Available).Sum(e => e.Amount);
        var held = entries.Where(e => e.Bucket == Bucket.Held).Sum(e => e.Amount);
        var totalAdded = entries.Where(e => e.EntryType == EntryType.TopUp).Sum(e => e.Amount);
        var totalSpent = entries
            .Where(e => e.EntryType is EntryType.Charge or EntryType.FeeIncome)
            .Sum(e => Math.Abs(e.Amount));
        var paymentHistory = await payments.Payments
            .AsNoTracking()
            .Where(p => p.CustomerId == customer.Id)
            .OrderByDescending(p => p.CreatedAt)
            .Take(10)
            .ToListAsync(ct);
        var credential = await db.CustomerCredentials.AsNoTracking()
            .SingleOrDefaultAsync(c => c.CustomerId == customer.Id, ct);

        return Results.Ok(new
        {
            customer = new
            {
                customer.Id,
                customer.FullName,
                customer.Phone,
                Email = credential?.Email,
                VerificationLevel = customer.VerificationLevel.ToString(),
                Status = customer.Status.ToString()
            },
            wallet = new
            {
                customer.WalletId,
                Available = available,
                Held = held,
                TotalAdded = totalAdded,
                TotalSpent = totalSpent
            },
            recentTransactions = entries.Take(10).Select(e => new
            {
                e.Id,
                e.Amount,
                e.Bucket,
                e.EntryType,
                e.Description,
                e.OperationKey,
                e.CreatedAt
            }),
            recentPayments = paymentHistory.Select(p => new
            {
                p.Id,
                p.Reference,
                p.Amount,
                p.Fee,
                p.Total,
                Status = MapCustomerStatus(p.Status),
                RawStatus = p.Status.ToString(),
                p.BillerReference,
                p.FailureReason,
                p.CreatedAt,
                p.UpdatedAt
            })
        });
    }

    private static async Task<IResult> LedgerAsync(
        ClaimsPrincipal user,
        FinanceDbContext db,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.WalletId == customer.WalletId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);
        return Results.Ok(entries);
    }

    private static async Task<IResult> TopUpAsync(
        ClaimsPrincipal user,
        CustomerTopUpRequest request,
        FinanceDbContext db,
        WalletService walletService,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();
        var key = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? Guid.NewGuid().ToString("N")
            : request.IdempotencyKey.Trim();
        try
        {
            await walletService.TopUpAsync(customer.WalletId, request.Amount, key, ct);
            var balance = await walletService.GetBalanceAsync(customer.WalletId, ct);
            return Results.Ok(new { success = true, balance, isDemo = true });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
    }

    private static async Task<IResult> CustomerInquiryAsync(
        ClaimsPrincipal user,
        InquiryRequest request,
        FinanceDbContext db,
        PaymentService service,
        CancellationToken ct)
    {
        if (await GetCustomerAsync(user, db, ct) is null)
            return Results.Unauthorized();
        return await InquiryAsync(request, service, ct);
    }

    private static async Task<IResult> InquiryAsync(InquiryRequest request, PaymentService service, CancellationToken ct)
    {
        try
        {
            var result = await service.InquireAsync(request, ct);
            return result.IsSuccess
                ? Results.Ok(result)
                : Results.BadRequest(new { error = result.FailureReason });
        }
        catch (KeyNotFoundException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> CustomerPaymentAsync(
        ClaimsPrincipal user,
        CustomerPaymentRequest request,
        FinanceDbContext db,
        PaymentService service,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();
        try
        {
            var payment = await service.ExecuteAsync(new ExecutePaymentRequest(
                customer.Id,
                request.ServiceId,
                request.BillAccountRef,
                request.Amount,
                request.IdempotencyKey,
                request.AgentId,
                request.InquiryId,
                request.InquiryReference,
                request.SimulateFailure,
                request.SimulateAsync), ct);
            return Results.Ok(payment);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> CustomerPaymentsAsync(
        ClaimsPrincipal user,
        FinanceDbContext db,
        PaymentDbContext payments,
        CancellationToken ct)
    {
        var customer = await GetCustomerAsync(user, db, ct);
        if (customer is null)
            return Results.Unauthorized();
        var rows = await payments.Payments.AsNoTracking()
            .Where(p => p.CustomerId == customer.Id)
            .Include(p => p.StatusChanges)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
        return Results.Ok(rows.Select(p => new
        {
            p.Id,
            p.Reference,
            p.Amount,
            p.Fee,
            p.Total,
            Status = MapCustomerStatus(p.Status),
            RawStatus = p.Status.ToString(),
            p.BillerReference,
            p.FailureReason,
            p.CreatedAt,
            p.UpdatedAt
        }));
    }

    private static async Task<Customer?> GetCustomerAsync(
        ClaimsPrincipal user,
        FinanceDbContext db,
        CancellationToken ct)
    {
        var value = user.FindFirstValue("customer_id");
        return Guid.TryParse(value, out var customerId)
            ? await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct)
            : null;
    }

    private static string MapCustomerStatus(Payments.Domain.PaymentStatus status) =>
        status switch
        {
            Payments.Domain.PaymentStatus.Initiated => "Pending",
            Payments.Domain.PaymentStatus.FundsHeld => "Processing",
            Payments.Domain.PaymentStatus.SentToBiller => "Processing",
            Payments.Domain.PaymentStatus.Completed => "Completed",
            Payments.Domain.PaymentStatus.Failed => "Failed",
            Payments.Domain.PaymentStatus.Unknown => "Pending",
            Payments.Domain.PaymentStatus.Rejected => "Rejected",
            Payments.Domain.PaymentStatus.Refunded => "Cancelled",
            _ => "Pending"
        };

    private static async Task SignInAsync(
        HttpContext http,
        Customer customer,
        Wallet wallet,
        string email)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, customer.Id.ToString()),
            new Claim(ClaimTypes.Name, customer.FullName),
            new Claim("customer_id", customer.Id.ToString()),
            new Claim("wallet_id", wallet.Id.ToString()),
            new Claim(ClaimTypes.Email, email)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties
            {
                IsPersistent = true,
                AllowRefresh = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7)
            });
    }

    private static (string Hash, string Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            100_000,
            HashAlgorithmName.SHA256,
            32);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    private static bool VerifyPassword(string password, CustomerCredential credential)
    {
        try
        {
            var salt = Convert.FromBase64String(credential.PasswordSalt);
            var expected = Convert.FromBase64String(credential.PasswordHash);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                100_000,
                HashAlgorithmName.SHA256,
                expected.Length);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
