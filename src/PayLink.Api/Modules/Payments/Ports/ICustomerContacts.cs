namespace PayLink.Api.Modules.Payments.Ports;

public interface ICustomerContacts
{
    Task<string> GetPhoneAsync(Guid customerId, CancellationToken cancellationToken = default);
}
