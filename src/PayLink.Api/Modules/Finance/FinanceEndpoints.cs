using Microsoft.EntityFrameworkCore;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed record AccountRequest(string FullName, string Phone);

public sealed record TopUpRequest(decimal Amount, string IdempotencyKey);

public sealed record VerificationRequest(VerificationLevel Level, string Reason);

public static class FinanceEndpoints
{
    // No authentication yet: the actor comes from X-Actor-Id, like the catalog admin endpoints.
    public static IEndpointRouteBuilder MapFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        var accounts = app.MapGroup("/api/accounts").WithTags("Accounts");
        accounts.MapPost("/customers", (AccountRequest r, FinanceDbContext db, CancellationToken ct) =>
            CreateAsync(db, WalletType.Customer, r, ct));
        accounts.MapPost("/agents", (AccountRequest r, FinanceDbContext db, CancellationToken ct) =>
            CreateAsync(db, WalletType.Agent, r, ct));
        accounts.MapGet("/customers/{id:guid}", async (Guid id, FinanceDbContext db, CancellationToken ct) =>
            await db.Customers.FindAsync([id], ct) is { } c ? Results.Ok(c) : Results.NotFound());
        accounts.MapPut("/customers/{id:guid}/verification", async (Guid id, VerificationRequest r, HttpContext http, FinanceDbContext db, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var customer = await db.Customers.FindAsync([id], ct);
            if (customer is null)
            {
                return Results.NotFound();
            }

            if (string.IsNullOrWhiteSpace(r.Reason) || !Enum.IsDefined(r.Level))
            {
                return Results.BadRequest(new { error = "A valid level and a reason are required." });
            }

            customer.VerificationLevel = r.Level;
            await db.SaveChangesAsync(ct);
            _ = Guid.TryParse(http.Request.Headers["X-Actor-Id"].ToString(), out var actor);
            await bus.PublishAsync(new AdminActionPerformedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, actor, "VERIFICATION_CHANGED", "customer", id, $"level={r.Level}", r.Reason), ct);
            return Results.Ok(customer);
        });

        var wallets = app.MapGroup("/api/wallets").WithTags("Wallet");
        wallets.MapGet("/{walletId:guid}", async (Guid walletId, IWallet wallet, CancellationToken ct) =>
            Results.Ok(await wallet.GetBalanceAsync(walletId, ct)));
        wallets.MapGet("/{walletId:guid}/ledger", async (Guid walletId, FinanceDbContext db, CancellationToken ct) =>
            Results.Ok(await db.LedgerEntries.AsNoTracking().Where(e => e.WalletId == walletId).OrderByDescending(e => e.CreatedAt).ToListAsync(ct)));
        wallets.MapPost("/{walletId:guid}/top-ups", async (Guid walletId, TopUpRequest r, HttpContext http, WalletService service, FinanceDbContext db, CancellationToken ct) =>
        {
            if (!await db.Wallets.AnyAsync(w => w.Id == walletId && w.Type != WalletType.PaylinkFees, ct))
            {
                return Results.NotFound();
            }

            if (r.Amount <= 0 || Money.Round(r.Amount) != r.Amount || string.IsNullOrWhiteSpace(r.IdempotencyKey) || r.IdempotencyKey.Length > 100)
            {
                return Results.BadRequest(new { error = "A positive amount (2 decimals) and an idempotency key are required." });
            }

            _ = Guid.TryParse(http.Request.Headers["X-Actor-Id"].ToString(), out var actorId);
            await service.TopUpAsync(walletId, r.Amount, r.IdempotencyKey, ct, actorId);
            return Results.Ok(await service.GetBalanceAsync(walletId, ct));
        });
        return app;
    }

    private static async Task<IResult> CreateAsync(FinanceDbContext db, WalletType type, AccountRequest request, CancellationToken ct)
    {
        var name = request.FullName?.Trim() ?? "";
        var phone = request.Phone?.Trim() ?? "";
        if (name.Length is 0 or > 200 || phone.Length is 0 or > 20)
        {
            return Results.BadRequest(new { error = "Name and phone are required." });
        }

        var exists = type == WalletType.Customer
            ? await db.Customers.AnyAsync(c => c.Phone == phone, ct)
            : await db.Agents.AnyAsync(a => a.Phone == phone, ct);
        if (exists)
        {
            return Results.Conflict(new { error = "The phone number is already registered." });
        }

        var wallet = new Wallet { Id = Guid.NewGuid(), Type = type };
        var id = Guid.NewGuid();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Wallets.Add(wallet);
            await db.SaveChangesAsync(ct);

            if (type == WalletType.Customer)
            {
                db.Customers.Add(new Customer { Id = id, WalletId = wallet.Id, FullName = name, Phone = phone });
            }
            else
            {
                db.Agents.Add(new Agent { Id = id, WalletId = wallet.Id, FullName = name, Phone = phone });
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }

        return Results.Ok(new { id, walletId = wallet.Id });
    }
}
