using System.Collections.Concurrent;

namespace PayLink.Billers.TopUpNet;

public interface ICallbackDeduplicator
{
    /// <summary>Atomically marks the key. Returns false if it was already marked (duplicate).</summary>
    bool TryMarkProcessed(string key);

    /// <summary>Undo the mark (used when handing the outcome to the payment core failed, so the biller's retry works).</summary>
    void Release(string key);
}

/// <summary>In-memory and thread-safe. For production, back it with a table that has a UNIQUE key.</summary>
public sealed class InMemoryCallbackDeduplicator : ICallbackDeduplicator
{
    private readonly ConcurrentDictionary<string, byte> _seen = new();
    public bool TryMarkProcessed(string key) => _seen.TryAdd(key, 0);
    public void Release(string key) => _seen.TryRemove(key, out _);
}
