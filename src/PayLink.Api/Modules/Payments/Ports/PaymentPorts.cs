using PayLink.Api.Modules.Payments.Ports;

namespace PayLink.Api.Modules.Payments.Ports;

public sealed class DefaultCustomerContacts : ICustomerContacts
{
    public Task<string> GetPhoneAsync(Guid customerId, CancellationToken cancellationToken = default)
        => Task.FromResult(string.Empty);
}

public sealed class UnavailableRefundWallet : IRefundWallet
{
    public Task<bool> RefundAsync(Guid paymentId, decimal amount, Guid requestId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);
}
