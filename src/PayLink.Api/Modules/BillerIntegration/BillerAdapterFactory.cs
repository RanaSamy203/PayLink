using PayLink.Contracts;
using PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

namespace PayLink.Api.Modules.BillerIntegration;

public sealed class BillerAdapterFactory : IBillerAdapterFactory
{
    private readonly IReadOnlyDictionary<string, IBillerAdapter> _adapters;

    public BillerAdapterFactory(IEnumerable<IBillerAdapter> adapters)
        => _adapters = adapters.ToDictionary(
            adapter => adapter.BillerCode,
            StringComparer.OrdinalIgnoreCase);

    public IBillerAdapter GetAdapter(BillerServiceInfo service)
    {
        ArgumentNullException.ThrowIfNull(service);

        if (_adapters.TryGetValue(service.BillerCode, out var adapter))
            return adapter;

        throw new NotSupportedException(
            $"Biller '{service.BillerCode}' is not supported.");
    }
}