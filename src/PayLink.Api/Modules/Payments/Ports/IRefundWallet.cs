namespace PayLink.Api.Modules.Payments.Ports;

public interface IRefundWallet
{
    Task<bool> RefundAsync(Guid paymentId, decimal amount, Guid requestId, CancellationToken cancellationToken = default);
}
