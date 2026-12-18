using Xunit;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Billers;
using PayLink.Billers.AquaCo;
using PayLink.Billers.Contracts;
using PayLink.Billers.ElectroCo;
using PayLink.Billers.Factory;
using PayLink.Billers.NetCo;
using PayLink.Billers.TopUpNet;

namespace PayLink.Billers.Tests;

public class ElectroCoTests
{
    private static ElectroCoAdapter Make(HttpClient c, Action<BillersOptions>? tweak = null) =>
        new(c, T.Opts(tweak), NullLogger<ElectroCoAdapter>.Instance);

    private static readonly BillerPaymentRequest Pay = new("PAY-1", "123456", 352.50m);

    // Hard case 2: ElectroCo takes too long -> Unknown (money stays held, no refund)
    [Fact]
    public async Task Slow_biller_gives_Unknown()
    {
        var adapter = Make(T.Client(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return T.Json("{}");
        }), o => o.TimeoutSeconds = 0.1);

        var result = await adapter.PayAsync(Pay);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task V1_paid_is_Confirmed()
    {
        var adapter = Make(T.Client(_ => T.Json("""{"status":"paid","transactionId":"E-9"}""")));

        var result = await adapter.PayAsync(Pay);

        Assert.Equal(BillerPaymentStatus.Confirmed, result.Status);
        Assert.Equal("E-9", result.BillerReference);
    }

    [Fact]
    public async Task Server_error_is_Unknown_not_Refused()
    {
        var adapter = Make(T.Client(_ => T.Json("{}", HttpStatusCode.InternalServerError)));

        var result = await adapter.PayAsync(Pay);

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }

    // Change request: v2 = piasters + signature, only this adapter changes
    [Fact]
    public async Task V2_sends_piasters_and_valid_signature()
    {
        string? body = null; string? sig = null; string? keyId = null;
        var adapter = Make(T.Client(async (req, _) =>
        {
            body = await req.Content!.ReadAsStringAsync();
            sig = req.Headers.GetValues("X-ElectroCo-Signature").Single();
            keyId = req.Headers.GetValues("X-ElectroCo-KeyId").Single();
            return T.Json("""{"paymentRef":"PAY-1","status":"Paid","transactionId":"E-2","message":"Payment confirmed."}""");
        }), o => { o.ElectroCo.ApiVersion = 2; });

        var result = await adapter.PayAsync(Pay);

        Assert.Equal(BillerPaymentStatus.Confirmed, result.Status);
        using var d = JsonDocument.Parse(body!);
        Assert.Equal(35250, d.RootElement.GetProperty("amountPiasters").GetInt64());
        Assert.Equal("PAY-1", d.RootElement.GetProperty("paymentRef").GetString());
        Assert.Equal("123456", d.RootElement.GetProperty("meterRef").GetString());
        Assert.Equal(T.Sign("electro-key", body!), sig);
        Assert.Equal("electro-key-id", keyId);
    }

    [Fact]
    public async Task V2_inquiry_converts_piasters_to_pounds()
    {
        var adapter = Make(T.Client(_ => T.Json("""{"inquiryRef":"I1","meterRef":"123456","customerName":"Test Customer","outstandingPiasters":35000,"currency":"EGP","status":"Outstanding"}""")),
            o => o.ElectroCo.ApiVersion = 2);

        var result = await adapter.InquireAsync(new BillInquiryRequest("123456"));

        Assert.True(result.Found);
        Assert.Equal(350.00m, result.Amount);
    }


    [Fact]
    public void V2_without_signing_key_fails_at_startup()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Make(T.Client(_ => T.Json("{}")), o => { o.ElectroCo.ApiVersion = 2; o.ElectroCo.SigningKey = ""; }));
    }

    // Resilience: an ElectroCo outage must not affect AquaCo
    [Fact]
    public async Task Electro_outage_does_not_affect_other_billers()
    {
        var electro = Make(T.Client((_, _) => throw new HttpRequestException("connection refused")));
        var aqua = new AquaCoAdapter(T.Client(_ => T.Json("""{"paymentRef":"PAY-1","status":"Paid","providerReference":"A-1","message":"ok"}""")),
            T.Opts(), NullLogger<AquaCoAdapter>.Instance);

        Assert.Equal(BillerPaymentStatus.Unknown, (await electro.PayAsync(Pay)).Status);
        Assert.Equal(BillerPaymentStatus.Confirmed, (await aqua.PayAsync(Pay)).Status);
    }
}

public class AquaCoTests
{
    private static AquaCoAdapter Make(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(T.Client(handler), T.Opts(), NullLogger<AquaCoAdapter>.Instance);

    [Fact]
    public async Task Inquiry_maps_outstanding_piasters_to_pounds()
    {
        var adapter = Make(_ => T.Json("""{"inquiryRef":"I1","accountRef":"S-77","customerLabel":"Test Customer","outstandingPiasters":35000,"currency":"EGP","billingPeriod":"2026-01","status":"Outstanding"}"""));

        var result = await adapter.InquireAsync(new BillInquiryRequest("S-77"));

        Assert.True(result.Found);
        Assert.Equal(350.00m, result.Amount);
        Assert.Equal("Test Customer", result.CustomerName);
        Assert.Equal("I1", result.BillReference);
    }

    [Fact]
    public async Task Paid_payment_is_Confirmed()
    {
        var adapter = Make(_ => T.Json("""{"paymentRef":"PAY-3","status":"Paid","providerReference":"A-1","message":"Payment confirmed."}"""));

        var result = await adapter.PayAsync(new BillerPaymentRequest("PAY-3", "S-77", 100m));

        Assert.Equal(BillerPaymentStatus.Confirmed, result.Status);
        Assert.Equal("A-1", result.BillerReference);
    }

    [Fact]
    public async Task Failed_payment_is_Refused_with_reason()
    {
        var adapter = Make(_ => T.Json("""{"paymentRef":"PAY-2","status":"Failed","providerReference":"AQ-DECLINED","message":"Payment was declined by the mock biller."}"""));

        var result = await adapter.PayAsync(new BillerPaymentRequest("PAY-2", "S-77", 500m));

        Assert.Equal(BillerPaymentStatus.Refused, result.Status);
        Assert.Equal("AQ-DECLINED", result.ErrorCode);
        Assert.Contains("declined", result.Message);
    }

    [Fact]
    public async Task Garbage_response_is_Unknown()
    {
        var adapter = Make(_ => T.Json("not json"));

        var result = await adapter.PayAsync(new BillerPaymentRequest("PAY-4", "S-77", 100m));

        Assert.Equal(BillerPaymentStatus.Unknown, result.Status);
    }
}

public class TopUpNetTests
{
    [Fact]
    public async Task Pay_returns_Accepted_and_sends_callback_url()
    {
        string? body = null;
        var adapter = new TopUpNetAdapter(T.Client(async (req, _) =>
        {
            body = await req.Content!.ReadAsStringAsync();
            return T.Json("""{"status":"accepted"}""");
        }), T.Opts(), NullLogger<TopUpNetAdapter>.Instance);

        var result = await adapter.PayAsync(new BillerPaymentRequest("PAY-5", "01012345678", 50m));

        Assert.Equal(BillerPaymentStatus.Accepted, result.Status);
        Assert.Contains("callbackUrl", body);
    }

    private static (TopUpNetCallbackHandler Handler, RecordingSink Sink) MakeHandler()
    {
        var sink = new RecordingSink();
        return (new TopUpNetCallbackHandler(sink, new InMemoryCallbackDeduplicator(), T.Opts(),
            NullLogger<TopUpNetCallbackHandler>.Instance), sink);
    }

    private const string SuccessBody = """{"reference":"PAY-5","status":"success"}""";

    // Hard case 6: callback arrives twice -> completes once, second is ignored
    [Fact]
    public async Task Duplicate_callback_is_processed_once()
    {
        var (handler, sink) = MakeHandler();
        var sig = T.Sign("topup-secret", SuccessBody);

        var first = await handler.HandleAsync(SuccessBody, sig);
        var second = await handler.HandleAsync(SuccessBody, sig);

        Assert.Equal(CallbackResult.Processed, first);
        Assert.Equal(CallbackResult.DuplicateIgnored, second);
        Assert.Single(sink.Calls);
        Assert.Equal(BillerPaymentStatus.Confirmed, sink.Calls[0].Status);
    }

    [Fact]
    public async Task Bad_signature_is_rejected_and_not_processed()
    {
        var (handler, sink) = MakeHandler();

        var result = await handler.HandleAsync(SuccessBody, "deadbeef");

        Assert.Equal(CallbackResult.InvalidSignature, result);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public async Task Failed_callback_maps_to_Refused()
    {
        var (handler, sink) = MakeHandler();
        var body = """{"reference":"PAY-6","status":"failed","errorCode":"E1","message":"no balance"}""";

        await handler.HandleAsync(body, T.Sign("topup-secret", body));

        Assert.Equal(BillerPaymentStatus.Refused, sink.Calls.Single().Status);
        Assert.Equal("E1", sink.Calls.Single().Error);
    }
}

public class NetCoTests
{
    [Fact]
    public async Task Pay_is_queued_and_never_throws_NotImplemented()
    {
        var queue = new InMemoryNetCoBatchQueue();
        var adapter = new NetCoAdapter(queue);

        var result = await adapter.PayAsync(new BillerPaymentRequest("PAY-7", "ADSL-1", 199.5m));
        var inquiry = await adapter.InquireAsync(new BillInquiryRequest("ADSL-1"));

        Assert.Equal(BillerPaymentStatus.Accepted, result.Status);
        Assert.Equal(1, queue.Count);
        Assert.False(inquiry.Found);
        Assert.Equal("INQUIRY_NOT_SUPPORTED", inquiry.ErrorCode);
    }

    [Fact]
    public async Task Batch_csv_and_result_file_round_trip()
    {
        var queue = new InMemoryNetCoBatchQueue();
        var sink = new RecordingSink();
        var proc = new NetCoBatchProcessor(queue, sink, new InMemoryCallbackDeduplicator(),
            NullLogger<NetCoBatchProcessor>.Instance);
        await new NetCoAdapter(queue).PayAsync(new BillerPaymentRequest("PAY-8", "ADSL-2", 120m));

        var csv = proc.BuildBatchCsv();
        var summary = await proc.ApplyResultFileAsync("reference,status,errorCode,message\nPAY-8,success,,\nPAY-8,success,,\nbad line\n");

        Assert.Contains("PAY-8,ADSL-2,120.00", csv);
        Assert.Equal(0, queue.Count);
        Assert.Equal(new BatchResultSummary(1, 1, 1), summary);
        Assert.Equal(BillerPaymentStatus.Confirmed, sink.Calls.Single().Status);
    }
}

public class FactoryTests
{
    private sealed class FakeNewBiller : IBillerAdapter
    {
        public string BillerCode => "NEWCO";
        public bool SupportsLiveInquiry => true;
        public Task<BillInquiryResult> InquireAsync(BillInquiryRequest r, CancellationToken ct = default) =>
            Task.FromResult(BillInquiryResult.Ok(10m, null, null));
        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest r, CancellationToken ct = default) =>
            Task.FromResult(BillerPaymentResult.Confirmed("N-1"));
        public Task<BillerPaymentResult> QueryStatusAsync(string r, CancellationToken ct = default) =>
            Task.FromResult(BillerPaymentResult.Confirmed("N-1"));
    }

    private static IBillerAdapter[] Standard() => new IBillerAdapter[]
    {
        new ElectroCoAdapter(T.Client(_ => T.Json("{}")), T.Opts(), NullLogger<ElectroCoAdapter>.Instance),
        new NetCoAdapter(new InMemoryNetCoBatchQueue())
    };

    [Fact]
    public void Resolves_by_code_case_insensitively()
    {
        var factory = new BillerAdapterFactory(Standard());

        Assert.IsType<ElectroCoAdapter>(factory.Create("electroco"));
        Assert.IsType<NetCoAdapter>(factory.Create("NETCO"));
    }

    [Fact]
    public void Unknown_code_throws_BillerNotSupported()
    {
        var factory = new BillerAdapterFactory(Standard());

        Assert.Throws<BillerNotSupportedException>(() => factory.Create("NOPE"));
    }

    // Hard case 8: a new biller = a new adapter + registration, the factory and other adapters are untouched
    [Fact]
    public async Task New_biller_works_without_changing_existing_code()
    {
        var factory = new BillerAdapterFactory(Standard().Append(new FakeNewBiller()));

        var result = await factory.Create("NEWCO").PayAsync(new BillerPaymentRequest("P", "A", 10m));

        Assert.Equal(BillerPaymentStatus.Confirmed, result.Status);
        Assert.Contains("ELECTROCO", factory.SupportedCodes);
    }

    [Fact]
    public void Duplicate_codes_fail_fast()
    {
        var a = new NetCoAdapter(new InMemoryNetCoBatchQueue());
        var b = new NetCoAdapter(new InMemoryNetCoBatchQueue());

        Assert.Throws<ArgumentException>(() => new BillerAdapterFactory(new IBillerAdapter[] { a, b }));
    }
}
