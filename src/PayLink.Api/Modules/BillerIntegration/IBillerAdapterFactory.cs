using PayLink.Contracts;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration;

public interface IBillerAdapterFactory
{
    IBillerAdapter GetAdapter(BillerServiceInfo service);
}
