using PayLink.Billers.Contracts;

namespace PayLink.Billers.Factory;

/// <summary>
/// Factory over every registered IBillerAdapter. Adding a biller = a new adapter class + one DI line.
/// This class (and every other module) stays unchanged.
/// </summary>
public sealed class BillerAdapterFactory : IBillerAdapterFactory
{
    private readonly IReadOnlyDictionary<string, IBillerAdapter> _adapters;

    public BillerAdapterFactory(IEnumerable<IBillerAdapter> adapters) =>
        // Fails fast at startup if two adapters share a code.
        _adapters = adapters.ToDictionary(a => a.BillerCode, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> SupportedCodes => _adapters.Keys.ToList();

    public IBillerAdapter Create(string billerCode) =>
        _adapters.TryGetValue(billerCode ?? "", out var adapter)
            ? adapter
            : throw new BillerNotSupportedException(billerCode ?? "(null)");
}
