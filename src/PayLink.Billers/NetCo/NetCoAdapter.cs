using System.Collections.Concurrent;
using PayLink.Billers.Contracts;

namespace PayLink.Billers.NetCo;

public interface INetCoBatchQueue
{
    int Count { get; }
    void Enqueue(BillerPaymentRequest request);
    IReadOnlyList<BillerPaymentRequest> DrainAll();
}

public sealed class InMemoryNetCoBatchQueue : INetCoBatchQueue
{
    private readonly ConcurrentQueue<BillerPaymentRequest> _q = new();
    public int Count => _q.Count;
    public void Enqueue(BillerPaymentRequest request) => _q.Enqueue(request);

    public IReadOnlyList<BillerPaymentRequest> DrainAll()
    {
        var list = new List<BillerPaymentRequest>();
        while (_q.TryDequeue(out var item)) list.Add(item);
        return list;
    }
}

/// <summary>Daily batch biller: no live inquiry; payments are queued and sent once a day as a CSV file.</summary>
public sealed class NetCoAdapter : IBillerAdapter
{
    public const string Code = "NETCO";
    private readonly INetCoBatchQueue _queue;

    public NetCoAdapter(INetCoBatchQueue queue) => _queue = queue;

    public string BillerCode => Code;
    public bool SupportsLiveInquiry => false;

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default) =>
        Task.FromResult(BillInquiryResult.Fail("INQUIRY_NOT_SUPPORTED",
            "NetCo has no live inquiry; use the amount entered by the customer."));

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default)
    {
        _queue.Enqueue(request);
        return Task.FromResult(BillerPaymentResult.Accepted("Queued for the daily NetCo batch file"));
    }

    public Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default) =>
        Task.FromResult(BillerPaymentResult.Accepted("Waiting for the NetCo result file"));
}
