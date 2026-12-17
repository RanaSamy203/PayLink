using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.Payments.Ports;
using PayLink.Api.Modules.Payments.Fraud;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments;

public sealed record BillInquiryRequest(Guid ServiceId, Guid CustomerId, string BillAccountRef);
public sealed record PaymentRequest(Guid ServiceId, Guid CustomerId, Guid? AgentId, string BillAccountRef, decimal Amount, string IdempotencyKey, Guid? InquiryId = null);
public sealed class PaymentException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class PaymentService(
    PaymentDbContext payments,
    IBillerCatalog catalog,
    IBillerAdapterFactory adapterFactory,
    IWallet wallet,
    IFeeCalculator feeCalculator,
    IEventBus eventBus,
    ICustomerContacts customerContacts,
    IOptions<PaymentOptions> options,
    TimeProvider clock,
    ILogger<PaymentService> logger)
{
    private static readonly SemaphoreSlim[] Locks = Enumerable.Range(0, 64)
        .Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public async Task<object> InquireAsync(BillInquiryRequest request, CancellationToken ct = default)
    {
        var service = await catalog.GetServiceAsync(request.ServiceId, ct)
            ?? throw new PaymentException(404, "The selected biller service is not available.");

        var field = service.RequiredFields.FirstOrDefault();
        if (field?.ValidationRegex is not null &&
            !Regex.IsMatch(request.BillAccountRef, field.ValidationRegex))
            throw new PaymentException(400, $"{field.Label} is not valid.");

        if (!service.SupportsInquiry)
            throw new PaymentException(400, "This service does not support inquiry.");

        var adapter = adapterFactory.GetAdapter(service);
        var inquiry = await adapter.InquireAsync(new BillerInquiryRequest(
            request.BillAccountRef, service.BaseUrl, service.TimeoutSeconds), CancellationToken.None);
        if (inquiry.IsTimedOut)
            throw new PaymentException(504, "The biller timed out.");
        if (!inquiry.Found)
            throw new PaymentException(404, inquiry.Message ?? "Bill not found.");

        var fee = MoneyRound(await feeCalculator.CalculateAsync(service, inquiry.Amount, ct));
        var amount = MoneyRound(inquiry.Amount);
        return new
        {
            inquiryId = Guid.NewGuid(),
            billerReference = inquiry.InquiryRef,
            billerCode = service.BillerCode,
            amount,
            fee,
            total = MoneyRound(amount + fee),
            customerLabel = inquiry.CustomerLabel,
            status = "Found"
        };
    }

    public async Task<(Payment Payment, bool Replay)> SubmitAsync(PaymentRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var service = await catalog.GetServiceAsync(request.ServiceId, ct)
            ?? throw new PaymentException(404, "The selected biller service is not available.");
        var field = service.RequiredFields.FirstOrDefault();
        if (field?.ValidationRegex is not null &&
            !Regex.IsMatch(request.BillAccountRef, field.ValidationRegex))
            throw new PaymentException(400, $"{field.Label} is not valid.");

        var existing = await payments.Payments.Include(p => p.StatusChanges)
            .SingleOrDefaultAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, ct);
        var hash = HashRequest(request);
        if (existing is not null)
        {
            if (!string.Equals(existing.RequestHash, hash, StringComparison.Ordinal))
                throw new PaymentException(409, "The idempotency key was reused with conflicting payment data.");
            return (existing, true);
        }

        var fee = MoneyRound(await feeCalculator.CalculateAsync(service, request.Amount, ct));
        var amount = MoneyRound(request.Amount);
        var payment = Payment.Create(
            $"PL-{Guid.NewGuid():N}".ToUpperInvariant(),
            request.CustomerId,
            request.ServiceId,
            request.IdempotencyKey,
            hash,
            request.BillAccountRef,
            amount,
            fee,
            MoneyRound(amount + fee),
            clock.GetUtcNow(),
            request.AgentId,
            request.InquiryId);

        var stripe = Locks[(int)(request.CustomerId.GetHashCode() & 0x7fffffff) % Locks.Length];
        await stripe.WaitAsync(CancellationToken.None);
        try
        {
            existing = await payments.Payments.Include(p => p.StatusChanges)
                .SingleOrDefaultAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, CancellationToken.None);
            if (existing is not null)
            {
                if (!string.Equals(existing.RequestHash, hash, StringComparison.Ordinal))
                    throw new PaymentException(409, "The idempotency key was reused with conflicting payment data.");
                return (existing, true);
            }

            payments.Payments.Add(payment);
            try
            {
                await payments.SaveChangesAsync(CancellationToken.None);
            }
            catch (DbUpdateException)
            {
                payments.ChangeTracker.Clear();
                existing = await payments.Payments.Include(p => p.StatusChanges)
                    .SingleOrDefaultAsync(p => p.CustomerId == request.CustomerId && p.IdempotencyKey == request.IdempotencyKey, CancellationToken.None);
                if (existing is null)
                    throw;
                if (!string.Equals(existing.RequestHash, hash, StringComparison.Ordinal))
                    throw new PaymentException(409, "The idempotency key was reused with conflicting payment data.");
                return (existing, true);
            }

            var fraud = new FraudChainFactory(payments, options, clock).Create();
            var fraudResult = await fraud.HandleAsync(
                new FraudContext(request.CustomerId, request.Amount, service), CancellationToken.None);
            if (!fraudResult.Approved)
            {
                var reason = fraudResult.Reason ?? "Payment rejected by fraud checks.";
                payment.RecordFailureReason(reason);
                payment.TransitionTo(PaymentStatus.Rejected, "FRAUD_REJECTED", reason);
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishFailedAsync(payment, reason);
                return (payment, false);
            }

            var hold = await wallet.HoldAsync(new HoldRequest(
                payment.Id, payment.CustomerId, payment.Amount, payment.Fee, payment.AgentId), CancellationToken.None);
            if (!hold.Success)
            {
                payment.TransitionTo(PaymentStatus.Rejected, "LIMITS_OR_FUNDS_CHECK", hold.RejectionReason);
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishFailedAsync(payment, hold.RejectionReason ?? "Payment rejected.");
                return (payment, false);
            }

            payment.TransitionTo(PaymentStatus.FundsHeld, "FUNDS_HELD");
            payment.TransitionTo(PaymentStatus.SentToBiller, "BILLER_REQUEST_SENT");
            payment.ScheduleRetry(clock.GetUtcNow().AddMinutes(service.TimeoutSeconds / 60 + 1));
            await payments.SaveChangesAsync(CancellationToken.None);

            BillerPaymentResult result;
            try
            {
                var callbackUrl = string.IsNullOrWhiteSpace(options.Value.CallbackBaseUrl)
                    ? null
                    : $"{options.Value.CallbackBaseUrl.TrimEnd('/')}/api/callbacks/topupnet";
                result = await adapterFactory.GetAdapter(service).PayAsync(new BillerPaymentRequest(
                    payment.Reference, payment.BillAccountRef, payment.Amount, service.BaseUrl,
                    service.TimeoutSeconds, callbackUrl, payment.InquiryId?.ToString()), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                result = BillerPaymentResult.TimedOut();
            }

            await ApplyResultAsync(payment, result, service.BillerCode);
            return (payment, false);
        }
        finally
        {
            stripe.Release();
        }
    }

    public async Task<Payment?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await payments.Payments.Include(p => p.StatusChanges).SingleOrDefaultAsync(p => p.Id == id, ct);

    public async Task<Payment?> GetByReferenceAsync(string reference, CancellationToken ct = default) =>
        await payments.Payments.Include(p => p.StatusChanges).SingleOrDefaultAsync(p => p.Reference == reference, ct);

    public async Task ApplyReconciliationAsync(PaymentReconciledEvent evt, CancellationToken ct = default)
    {
        var payment = await payments.Payments.Include(p => p.StatusChanges)
            .SingleOrDefaultAsync(p => p.Reference == evt.Reference, CancellationToken.None);
        if (payment is null || payment.Status != PaymentStatus.Unknown)
            return;

        await ApplyResultAsync(payment,
            evt.ResolvedStatus.Equals("Completed", StringComparison.OrdinalIgnoreCase)
                ? BillerPaymentResult.Success(payment.BillerReference ?? payment.Reference)
                : BillerPaymentResult.Declined("not found by reconciliation"),
            "Reconciliation");
    }

    public async Task<int> RetryDueAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var due = await payments.Payments.Include(p => p.StatusChanges)
                .Where(p => (p.Status == PaymentStatus.Unknown || p.Status == PaymentStatus.SentToBiller) &&
                    p.NextRetryAt != null && p.NextRetryAt <= now)
                .OrderBy(p => p.NextRetryAt)
                .Take(50)
                .ToListAsync(CancellationToken.None);

        foreach (var payment in due)
        {
            var service = await catalog.GetServiceAsync(payment.ServiceId, CancellationToken.None);
            if (service is null)
            {
                payment.ScheduleRetry(null);
                await payments.SaveChangesAsync(CancellationToken.None);
                logger.LogWarning("Payment {Reference} retry stopped because its service is unavailable.", payment.Reference);
                continue;
            }

            var result = await adapterFactory.GetAdapter(service).PayAsync(new BillerPaymentRequest(
                payment.Reference,
                payment.BillAccountRef,
                payment.Amount,
                service.BaseUrl,
                service.TimeoutSeconds,
                string.IsNullOrWhiteSpace(options.Value.CallbackBaseUrl)
                    ? null
                    : $"{options.Value.CallbackBaseUrl.TrimEnd('/')}/api/callbacks/topupnet",
                payment.InquiryId?.ToString()), CancellationToken.None);
            await ApplyResultAsync(payment, result, service.BillerCode);
            if (payment.Status == PaymentStatus.Unknown)
            {
                payment.RegisterRetryAttempt();
                var delayIndex = Math.Min(payment.RetryCount - 1, options.Value.RetryDelaysMinutes.Length - 1);
                if (payment.RetryCount >= options.Value.RetryDelaysMinutes.Length)
                    payment.ScheduleRetry(null);
                else
                    payment.ScheduleRetry(now.AddMinutes(options.Value.RetryDelaysMinutes[delayIndex]));
                await payments.SaveChangesAsync(CancellationToken.None);
            }
            else if (payment.Status == PaymentStatus.SentToBiller)
            {
                payment.RegisterRetryAttempt();
                if (payment.RetryCount >= options.Value.RetryDelaysMinutes.Length)
                {
                    payment.TransitionTo(PaymentStatus.Unknown, "PENDING_CHECKS_EXHAUSTED",
                        "The biller remained pending; waiting for reconciliation.");
                    payment.ScheduleRetry(null);
                }
                else
                {
                    payment.ScheduleRetry(now.AddMinutes(options.Value.PendingCheckMinutes));
                }
                await payments.SaveChangesAsync(CancellationToken.None);
            }
        }
        return due.Count;
    }

    public async Task<bool> ApplyResultAsync(Payment payment, BillerPaymentResult result, string billerCode)
    {
        var stripe = Locks[(int)(payment.Id.GetHashCode() & 0x7fffffff) % Locks.Length];
        await stripe.WaitAsync(CancellationToken.None);
        try
        {
            await payments.Entry(payment).ReloadAsync(CancellationToken.None);
            await payments.Entry(payment).Collection(p => p.StatusChanges).LoadAsync(CancellationToken.None);
            if (payment.Status is PaymentStatus.Completed or PaymentStatus.Rejected or PaymentStatus.Refunded)
            {
                logger.LogWarning("Ignoring late result for payment {Reference} in final state {Status}", payment.Reference, payment.Status);
                return false;
            }

            payment.RecordBillerReference(result.BillerReference);
            if (result.IsSuccess)
            {
                await wallet.CompleteAsync(payment.Id, CancellationToken.None);
                payment.TransitionTo(PaymentStatus.Completed, "BILLER_CONFIRMED");
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishCompletedAsync(payment, billerCode);
            }
            else if (result.IsPending)
            {
                payment.ScheduleRetry(clock.GetUtcNow().AddMinutes(options.Value.PendingCheckMinutes));
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishUnknownAsync(payment, billerCode);
            }
            else if (result.IsTimedOut)
            {
                payment.TransitionTo(PaymentStatus.Unknown, "BILLER_TIMEOUT", result.FailureReason);
                payment.ResetRetries();
                payment.ScheduleRetry(clock.GetUtcNow().AddMinutes(options.Value.RetryDelaysMinutes.ElementAtOrDefault(0)));
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishUnknownAsync(payment, billerCode);
            }
            else
            {
                var reason = result.FailureReason ?? "Biller declined the payment.";
                payment.RecordFailureReason(reason);
                await wallet.ReleaseAsync(payment.Id, reason, CancellationToken.None);
                payment.TransitionTo(PaymentStatus.Failed, "BILLER_REFUSED", reason);
                payment.TransitionTo(PaymentStatus.Refunded, "FUNDS_RELEASED", reason);
                await payments.SaveChangesAsync(CancellationToken.None);
                await PublishFailedAsync(payment, reason);
            }
            return true;
        }
        finally
        {
            stripe.Release();
        }
    }

    private async Task PublishCompletedAsync(Payment payment, string billerCode)
    {
        try
        {
            await eventBus.PublishAsync(new PaymentCompletedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, payment.Id, payment.Reference,
                payment.CustomerId, await customerContacts.GetPhoneAsync(payment.CustomerId, CancellationToken.None),
                billerCode, payment.Amount, payment.Fee), CancellationToken.None);
        }
        catch (Exception ex) { logger.LogError(ex, "Failed to publish payment completed event for {Reference}", payment.Reference); }
    }

    private async Task PublishFailedAsync(Payment payment, string reason)
    {
        try
        {
            await eventBus.PublishAsync(new PaymentFailedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, payment.Id, payment.Reference,
                payment.CustomerId, await customerContacts.GetPhoneAsync(payment.CustomerId, CancellationToken.None),
                "", payment.Amount, reason), CancellationToken.None);
        }
        catch (Exception ex) { logger.LogError(ex, "Failed to publish payment failed event for {Reference}", payment.Reference); }
    }

    private async Task PublishUnknownAsync(Payment payment, string billerCode)
    {
        try
        {
            await eventBus.PublishAsync(new PaymentUnknownEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, payment.Id, payment.Reference,
                payment.CustomerId, await customerContacts.GetPhoneAsync(payment.CustomerId, CancellationToken.None),
                billerCode, payment.Amount), CancellationToken.None);
        }
        catch (Exception ex) { logger.LogError(ex, "Failed to publish payment unknown event for {Reference}", payment.Reference); }
    }

    private void Validate(PaymentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            throw new PaymentException(400, "An idempotency key is required and may contain at most 128 characters.");
        if (request.Amount <= 0m || MoneyRound(request.Amount) != request.Amount)
            throw new PaymentException(400, "The amount must be positive with at most 2 decimal places.");
    }

    private static decimal MoneyRound(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    private static string HashRequest(PaymentRequest request)
    {
        var value = $"{request.ServiceId}|{request.CustomerId}|{request.AgentId}|{request.BillAccountRef}|{request.Amount:F2}|{request.InquiryId}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }
}
