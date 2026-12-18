namespace PayLink.Contracts;

/// <summary>Wallet operations (owner: Member 1, used by Member 2). Repeating a call for the same payment has no extra effect.</summary>
public interface IWallet
{
    Task<WalletBalance> GetBalanceAsync(Guid walletId, CancellationToken ct = default);

    /// <summary>Checks the account and limits, then moves BillAmount + Fee from available to held.</summary>
    Task<HoldResult> HoldAsync(HoldRequest request, CancellationToken ct = default);

    /// <summary>The payment succeeded: charge the held money and pay the agent commission.</summary>
    Task CompleteAsync(Guid paymentId, CancellationToken ct = default);

    /// <summary>The payment failed: return the held money to the available balance.</summary>
    Task ReleaseAsync(Guid paymentId, string reason, CancellationToken ct = default);

    /// <summary>The payment completed: credit a successful refund without releasing or recreating the original hold.</summary>
    Task RefundAsync(Guid paymentId, decimal amount, string reason, CancellationToken ct = default);
}

public interface IFeeCalculator
{
    Task<decimal> CalculateAsync(BillerServiceInfo service, decimal amount, CancellationToken ct = default);
}

public sealed record WalletBalance(decimal Available, decimal Held);

public sealed record HoldRequest(Guid PaymentId, Guid CustomerId, decimal BillAmount, decimal Fee, Guid? AgentId = null);

public sealed record HoldResult(bool Success, string? RejectionReason = null);
