using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using LegacyContracts = PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Billers.Contracts;
using PayLink.Api.Modules.Finance;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments.Application;

public sealed record InquiryRequest(Guid ServiceId, string BillAccountRef);
public sealed record ExecutePaymentRequest(
    Guid CustomerId,
    Guid ServiceId,
    string BillAccountRef,
    decimal Amount,
    string IdempotencyKey,
    Guid? AgentId = null,
    Guid? InquiryId = null,
    string? InquiryReference = null,
    bool SimulateFailure = false,
    bool SimulateAsync = false);

public sealed class PaymentService(
    PaymentDbContext payments,
    FinanceDbContext finance,
    IBillerCatalog catalog,
    IWallet wallet,
    IFeeCalculator fees,
    IBillerAdapterFactory adapters,
    IEventBus bus,
    TimeProvider clock) : IBillerOutcomeSink
{
    public async Task<LegacyContracts.BillerInquiryResult> InquireAsync(InquiryRequest request, CancellationToken ct = default)
    {
        var service = await catalog.GetServiceAsync(request.ServiceId, ct)
            ?? throw new KeyNotFoundException("The biller service is not available.");
        if (!service.SupportsInquiry &&
            !string.Equals(service.BillerCode, "TOPUPNET", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This service does not support bill inquiry.");
        }

        var adapter = adapters.Create(service.BillerCode);
        var result = await adapter.InquireAsync(new PayLink.Billers.Contracts.BillInquiryRequest(request.BillAccountRef.Trim()), ct);
        return new LegacyContracts.BillerInquiryResult
        {
            IsSuccess = result.Found,
            InquiryReference = result.BillReference,
            Amount = result.Amount,
            FailureReason = result.Message ?? result.ErrorCode
        };

    }

    public async Task<Payment> ExecuteAsync(ExecutePaymentRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0 || Money.Round(request.Amount) != request.Amount)
        {
            throw new ArgumentException("The payment amount must be positive with at most 2 decimals.");
        }
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
        {
            throw new ArgumentException("A valid idempotency key is required.");
        }
        if (string.IsNullOrWhiteSpace(request.BillAccountRef))
        {
            throw new ArgumentException("A bill account reference is required.");
        }

        var hash = Hash(request);
        var existing = await payments.Payments.AsTracking()
            .SingleOrDefaultAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null)
        {
            if (!string.Equals(existing.RequestHash, hash, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The idempotency key was used with a different request.");
            }
            return existing;
        }

        var customer = await finance.Customers.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == request.CustomerId, ct)
            ?? throw new KeyNotFoundException("Customer not found.");

        var service = await catalog.GetServiceAsync(request.ServiceId, ct)
            ?? throw new KeyNotFoundException("The biller service is not available.");
        var fee = await fees.CalculateAsync(service, request.Amount, ct);
        var total = Money.Round(request.Amount + fee);
        var reference = $"PL-{clock.GetUtcNow():yyyyMMdd}-{Guid.NewGuid():N}";
        var payment = Payment.Create(reference, request.CustomerId, request.ServiceId, request.IdempotencyKey,
            hash, request.BillAccountRef.Trim(), request.Amount, fee, total, clock.GetUtcNow(),
            request.AgentId, request.InquiryId);

        payments.Payments.Add(payment);
        try
        {
            await payments.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            var duplicateExists = await payments.Payments.AsNoTracking()
                .AnyAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, ct);
            if (!duplicateExists)
            {
                throw;
            }

            var repeated = await payments.Payments.AsTracking()
                .SingleAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, ct);
            if (!string.Equals(repeated.RequestHash, hash, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The idempotency key was used with a different request.");
            }
            return repeated;
        }

        var held = await wallet.HoldAsync(new HoldRequest(payment.Id, customer.Id, request.Amount, fee, request.AgentId), ct);
        if (!held.Success)
        {
            payment.TransitionTo(PaymentStatus.Rejected, "PAYMENT_REJECTED", held.RejectionReason);
            await payments.SaveChangesAsync(ct);
            return payment;
        }

        payment.TransitionTo(PaymentStatus.FundsHeld, "FUNDS_HELD");
        payment.TransitionTo(PaymentStatus.SentToBiller, "SENT_TO_BILLER");
        await payments.SaveChangesAsync(ct);

        try
        {
            var adapter = adapters.Create(service.BillerCode);
            var result = await adapter.PayAsync(new BillerPaymentRequest(payment.Reference, payment.BillAccountRef, payment.Amount), ct);

            payment.SetBillerReference(result.BillerReference);
            switch (result.Status)
            {
                case BillerPaymentStatus.Confirmed:
                    await wallet.CompleteAsync(payment.Id, ct);
                    payment.TransitionTo(PaymentStatus.Completed, "PAYMENT_COMPLETED");
                    payment.ClearRetry();
                    await payments.SaveChangesAsync(ct);
                    await bus.PublishAsync(new PaymentCompletedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
                        payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode,
                        payment.Amount, payment.Fee), ct);
                    break;
                case BillerPaymentStatus.Accepted:
                    payment.TransitionTo(PaymentStatus.Unknown, "BILLER_PENDING", result.Message ?? "Biller outcome is pending.");
                    ScheduleRetry(payment);
                    await payments.SaveChangesAsync(ct);
                    await bus.PublishAsync(new PaymentUnknownEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
                        payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode, payment.Amount), ct);
                    break;
                case BillerPaymentStatus.Refused:
                    await wallet.ReleaseAsync(payment.Id, result.Message ?? result.ErrorCode ?? "Payment failed", ct);
                    payment.TransitionTo(PaymentStatus.Failed, "PAYMENT_FAILED", result.Message ?? result.ErrorCode);
                    payment.ClearRetry();
                    await payments.SaveChangesAsync(ct);
                    await bus.PublishAsync(new PaymentFailedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
                        payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode,
                        payment.Amount, result.Message ?? result.ErrorCode ?? "Payment failed"), ct);
                    break;
                default:
                    await MarkUnknownAsync(payment, customer, service, result.Message ?? result.ErrorCode ?? "Biller outcome unknown.", ct);
                    break;
            }
        }
        catch (OperationCanceledException)
 when (!ct.IsCancellationRequested)
        {
            await MarkUnknownAsync(payment, customer, service, "Biller call timed out.", ct);
        }
        catch (HttpRequestException ex)
        {
            await MarkUnknownAsync(payment, customer, service, $"Biller call failed: {ex.Message}", ct);
        }

        return payment;
    }

    public async Task OnBillerOutcomeAsync(string paymentReference, BillerPaymentStatus status,
        string? errorCode, string? message, CancellationToken ct = default)
    {
        var payment = await payments.Payments.AsTracking()
            .SingleOrDefaultAsync(p => p.Reference == paymentReference, ct);
        if (payment is null) return;
        if (payment.Status is PaymentStatus.Completed or PaymentStatus.Failed or PaymentStatus.Refunded) return;

        var customer = await finance.Customers.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == payment.CustomerId, ct);
        var service = await catalog.GetServiceAsync(payment.ServiceId, ct);
        if (customer is null || service is null) return;

        if (status == BillerPaymentStatus.Confirmed)
        {
            await wallet.CompleteAsync(payment.Id, ct);
            payment.TransitionTo(PaymentStatus.Completed, "PAYMENT_COMPLETED");
            payment.ClearRetry();
            await payments.SaveChangesAsync(ct);
            await bus.PublishAsync(new PaymentCompletedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
                payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode,
                payment.Amount, payment.Fee), ct);
        }
        else if (status == BillerPaymentStatus.Refused)
        {
            await wallet.ReleaseAsync(payment.Id, message ?? errorCode ?? "Payment failed", ct);
            payment.TransitionTo(PaymentStatus.Failed, "PAYMENT_FAILED", message ?? errorCode);
            payment.ClearRetry();
            await payments.SaveChangesAsync(ct);
            await bus.PublishAsync(new PaymentFailedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
                payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode,
                payment.Amount, message ?? errorCode ?? "Payment failed"), ct);
        }
        else
        {
            await MarkUnknownAsync(payment, customer, service, message ?? "Biller outcome pending.", ct);
        }
    }

    public async Task<Payment?> LookupAsync(string reference, CancellationToken ct = default) =>
        await payments.Payments.AsNoTracking()
            .Include(p => p.StatusChanges)
            .SingleOrDefaultAsync(p => p.Reference == reference, ct);

    public async Task<Payment?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await payments.Payments.AsNoTracking()
            .Include(p => p.StatusChanges)
            .SingleOrDefaultAsync(p => p.Id == id, ct);

    public async Task<Payment?> GetByReferenceAsync(string reference, CancellationToken ct = default) =>
        await payments.Payments.AsTracking()
            .Include(p => p.StatusChanges)
            .SingleOrDefaultAsync(p => p.Reference == reference, ct);

    public async Task<bool> ApplyResultAsync(Payment payment, LegacyContracts.BillerPaymentResult result, string source, CancellationToken ct = default)
    {
        if (payment.Status is PaymentStatus.Completed or PaymentStatus.Failed or PaymentStatus.Refunded)
        {
            return false;
        }

        if (result.IsSuccess)
        {
            await wallet.CompleteAsync(payment.Id, ct);
            payment.SetBillerReference(result.BillerReference);
            payment.TransitionTo(PaymentStatus.Completed, "PAYMENT_COMPLETED");
        }
        else
        {
            await wallet.ReleaseAsync(payment.Id, result.FailureReason ?? $"{source} payment failed", ct);
            payment.SetBillerReference(result.BillerReference);
            payment.TransitionTo(PaymentStatus.Failed, "PAYMENT_FAILED", result.FailureReason);
        }

        await payments.SaveChangesAsync(ct);
        return true;
    }

    public async Task BlockCustomerAsync(Guid customerId, Guid actorId, string reason, CancellationToken ct = default)
    {
        var customer = await finance.Customers.SingleAsync(c => c.Id == customerId, ct);
        customer.Status = AccountStatus.Blocked;
        await finance.SaveChangesAsync(ct);
        await bus.PublishAsync(new AdminActionPerformedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
            actorId, "ACCOUNT_BLOCKED", "customer", customerId, "account status=BLOCKED", reason), ct);
    }

    public async Task UnblockCustomerAsync(Guid customerId, Guid actorId, string reason, CancellationToken ct = default)
    {
        var customer = await finance.Customers.SingleAsync(c => c.Id == customerId, ct);
        customer.Status = AccountStatus.Active;
        await finance.SaveChangesAsync(ct);
        await bus.PublishAsync(new AdminActionPerformedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
            actorId, "ACCOUNT_UNBLOCKED", "customer", customerId, "account status=ACTIVE", reason), ct);
    }

    public async Task<Payment> RefundAsync(string reference, decimal amount, Guid actorId, string reason, CancellationToken ct = default)
    {
        var payment = await payments.Payments.SingleAsync(p => p.Reference == reference, ct);
        if (payment.Status != PaymentStatus.Completed && payment.Status != PaymentStatus.Failed)
        {
            throw new InvalidOperationException("Only completed or failed payments are eligible for refund.");
        }

        var hold = await finance.Holds.AsNoTracking().SingleOrDefaultAsync(h => h.PaymentId == payment.Id, ct);
        if (hold is null)
        {
            throw new InvalidOperationException("No corresponding wallet hold exists.");
        }

        var refunded = await finance.LedgerEntries
            .Where(e => e.PaymentId == payment.Id && e.EntryType == EntryType.Refund)
            .SumAsync(e => e.Amount, ct);
        var refundable = payment.Total - Math.Abs(refunded);
        if (amount <= 0 || Money.Round(amount) != amount || amount > refundable)
        {
            throw new ArgumentException("Refund amount is invalid or exceeds the refundable amount.");
        }

        await wallet.RefundAsync(payment.Id, amount, $"Refund: {reason}", ct);
        payment.TransitionTo(PaymentStatus.Refunded, "PAYMENT_REFUNDED", reason);
        await payments.SaveChangesAsync(ct);
        await bus.PublishAsync(new PaymentFailedEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
            payment.Id, payment.Reference, payment.CustomerId, "", "REFUND", amount, reason), ct);
        return payment;
    }

    private async Task MarkUnknownAsync(Payment payment, Customer customer, BillerServiceInfo service, string reason, CancellationToken ct)
    {
        payment.TransitionTo(PaymentStatus.Unknown, "BILLER_TIMEOUT", reason);
        ScheduleRetry(payment);
        await payments.SaveChangesAsync(ct);
        await bus.PublishAsync(new PaymentUnknownEvent(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime,
            payment.Id, payment.Reference, customer.Id, customer.Phone, service.BillerCode, payment.Amount), ct);
    }

    private void ScheduleRetry(Payment payment)
    {
        var retryCount = payment.RetryCount + 1;
        var delayMinutes = retryCount switch
        {
            1 => 1,
            2 => 5,
            _ => 15
        };
        payment.ScheduleRetry(retryCount, clock.GetUtcNow().AddMinutes(delayMinutes));
    }

    private static string Hash(ExecutePaymentRequest request)
    {
        var json = JsonSerializer.Serialize(new
        {
            request.CustomerId,
            request.ServiceId,
            request.BillAccountRef,
            Amount = Money.Round(request.Amount),
            request.AgentId,
            request.InquiryId,
            request.InquiryReference
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }
}
