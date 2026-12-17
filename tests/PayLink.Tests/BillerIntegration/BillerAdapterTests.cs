using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Tests.BillerIntegration;

public sealed class BillerAdapterTests
{
    [Theory]
    [InlineData(HttpStatusCode.NotFound, "Meter was not found.")]
    [InlineData(HttpStatusCode.BadRequest, "{\"code\":\"EC-400\",\"message\":\"bad request\"}")]
    [InlineData(HttpStatusCode.InternalServerError, "{\"code\":\"EC-500\",\"message\":\"outage\"}")]
    public async Task ElectroCo_InquiryMapsErrorResponses(HttpStatusCode statusCode, string body)
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body)
        }));
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "123456", "http://electroco-mock:8080", 10));

        Assert.False(result.Found);
        Assert.False(result.IsTimedOut);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public async Task ElectroCo_InquiryTimeoutMapsToTimedOut()
    {
        var handler = new RecordingHandler(_ => throw new TaskCanceledException());
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "123456", "http://electroco-mock:8080", 1));

        Assert.True(result.IsTimedOut);
        Assert.False(result.Found);
    }

    [Fact]
    public async Task ElectroCo_InquiryMalformedResponseMapsToMalformed()
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}")
        }));
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "123456", "http://electroco-mock:8080", 10));

        Assert.False(result.Found);
        Assert.Equal("Malformed biller response.", result.Message);
    }

    [Fact]
    public async Task ElectroCo_InquiryUsesV1MeterRefContractAndMapsSnakeCaseResponse()
    {
        string? body = null;
        string? url = null;
        var handler = new RecordingHandler(async request =>
        {
            url = request.RequestUri?.ToString();
            body = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"meter_ref":"123456","customer_name":"Sara Hassan","amount_pounds":350,"status":"Outstanding"}""")
            };
        });
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions
            {
                ElectroCo = new BillerCredentials
                {
                    KeyId = "paylink-dev",
                    Secret = "test-secret"
                }
            }));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "123456", "http://electroco-mock:8080", 10));

        Assert.Equal("http://electroco-mock:8080/api/v1/inquiries", url);
        Assert.Contains("\"meter_ref\":\"123456\"", body);
        Assert.True(result.Found);
        Assert.Equal(350m, result.Amount);
        Assert.Equal("Sara Hassan", result.CustomerLabel);
        Assert.Equal("123456", result.InquiryRef);
    }

    [Fact]
    public async Task ElectroCo_ConvertsPoundsToPiastersAndSignsRawBody()
    {
        string? body = null;
        string? keyId = null;
        string? signature = null;
        var handler = new RecordingHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            keyId = request.Headers.GetValues("X-ElectroCo-KeyId").Single();
            signature = request.Headers.GetValues("X-ElectroCo-Signature").Single();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"Paid","providerReference":"EC-1","message":"Payment confirmed."}""")
            };
        });
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions
            {
                ElectroCo = new BillerCredentials
                {
                    KeyId = "paylink-dev",
                    Secret = "test-secret"
                }
            }));

        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "123456", 350.00m, "http://electroco-mock:8080", 10));

        Assert.True(result.IsSuccess);
        Assert.Contains("\"amountPiasters\":35000", body);
        Assert.Equal("paylink-dev", keyId);
        var expected = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes("test-secret"), Encoding.UTF8.GetBytes(body!))).ToLowerInvariant();
        Assert.Equal(expected, signature);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Declined")]
    [InlineData(HttpStatusCode.InternalServerError, "TimedOut")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "TimedOut")]
    public async Task ElectroCo_MapsHttpResponses(HttpStatusCode statusCode, string outcome)
    {
        var handler = new RecordingHandler(_ =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("""{"code":"EC-422","message":"declined"}""")
            }));
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "123456", 1m, "http://electroco-mock:8080", 10));

        Assert.Equal(outcome, result.Outcome.ToString());
    }

    [Fact]
    public async Task ElectroCo_TimeoutMapsToTimedOut()
    {
        var handler = new RecordingHandler(_ => throw new TaskCanceledException());
        var adapter = new ElectroCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "123456", 1m, "http://electroco-mock:8080", 1));

        Assert.True(result.IsTimedOut);
    }

    [Fact]
    public async Task AquaCo_ErrorDocumentMapsToDeclined()
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                "<Error><Code>AQ-422</Code><Message>Amount exceeds outstanding bill.</Message></Error>",
                Encoding.UTF8,
                "application/xml")
        }));
        var adapter = new AquaCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "200001", 100m, "http://aquaco-mock:8080", 10));

        Assert.Equal(BillerPaymentOutcome.Declined, result.Outcome);
        Assert.Contains("AQ-422", result.FailureReason);
    }

    [Fact]
    public async Task AquaCo_XmlAndFiveHundredMapCorrectly()
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("<Error><Code>AQ-500</Code><Message>outage</Message></Error>")
        }));
        var adapter = new AquaCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));
        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "200001", 100m, "http://aquaco-mock:8080", 10));
        Assert.True(result.IsTimedOut);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "Meter was not found.")]
    [InlineData(HttpStatusCode.InternalServerError, "biller unavailable")]
    public async Task AquaCo_InquiryMapsErrorResponses(HttpStatusCode statusCode, string body)
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body)
        }));
        var adapter = new AquaCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "200001", "http://aquaco-mock:8080", 10));

        Assert.False(result.Found);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public async Task AquaCo_InquirySuccessAndMalformedResponseMap()
    {
        var successHandler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "<InquiryResponse><OutstandingPiasters>12550</OutstandingPiasters><CustomerLabel>Omar Ali</CustomerLabel><InquiryRef>AQ-1</InquiryRef></InquiryResponse>",
                Encoding.UTF8,
                "application/xml")
        }));
        var successAdapter = new AquaCoAdapter(new HttpClient(successHandler),
            Options.Create(new BillerOptions()));
        var success = await successAdapter.InquireAsync(new BillerInquiryRequest(
            "200001", "http://aquaco-mock:8080", 10));
        Assert.True(success.Found);
        Assert.Equal(125.50m, success.Amount);
        Assert.Equal("Omar Ali", success.CustomerLabel);

        var malformedHandler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<broken>")
        }));
        var malformedAdapter = new AquaCoAdapter(new HttpClient(malformedHandler),
            Options.Create(new BillerOptions()));
        var malformed = await malformedAdapter.InquireAsync(new BillerInquiryRequest(
            "200001", "http://aquaco-mock:8080", 10));
        Assert.False(malformed.Found);
        Assert.Equal("Malformed biller response.", malformed.Message);
    }

    [Fact]
    public async Task AquaCo_InquiryTimeoutMapsToTimedOut()
    {
        var handler = new RecordingHandler(_ => throw new TaskCanceledException());
        var adapter = new AquaCoAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.InquireAsync(new BillerInquiryRequest(
            "200001", "http://aquaco-mock:8080", 1));

        Assert.True(result.IsTimedOut);
    }

    [Theory]
    [InlineData("Accepted", BillerPaymentOutcome.Pending)]
    [InlineData("Paid", BillerPaymentOutcome.Success)]
    [InlineData("Failed", BillerPaymentOutcome.Declined)]
    public async Task TopUpNet_MapsAsynchronousStatuses(
        string status,
        BillerPaymentOutcome expected)
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $$"""{"status":"{{status}}","providerReference":"TU-1","message":"top-up result"}""")
        }));
        var adapter = new TopUpNetAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));
        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "01012345678", 100m, "http://topupnet-mock:8080", 10,
            "http://paylink-api:8080/api/callbacks/topupnet"));

        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public async Task TopUpNet_InquiryIsNotSupported()
    {
        var adapter = new TopUpNetAdapter(new HttpClient(new RecordingHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)))),
            Options.Create(new BillerOptions()));

        await Assert.ThrowsAsync<NotSupportedException>(() => adapter.InquireAsync(
            new BillerInquiryRequest("01012345678", "http://topupnet-mock:8080", 10)));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Declined")]
    [InlineData(HttpStatusCode.InternalServerError, "TimedOut")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "TimedOut")]
    public async Task TopUpNet_MapsHttpErrorResponses(HttpStatusCode statusCode, string outcome)
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent("""{"message":"provider error"}""")
        }));
        var adapter = new TopUpNetAdapter(new HttpClient(handler),
            Options.Create(new BillerOptions()));

        var result = await adapter.PayAsync(new BillerPaymentRequest(
            "PL-1", "01012345678", 100m, "http://topupnet-mock:8080", 10));

        Assert.Equal(outcome, result.Outcome.ToString());
    }

    [Fact]
    public async Task TopUpNet_MalformedResponseTimesOutAndUnknownStatusPendings()
    {
        var malformedHandler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{")
        }));
        var malformed = new TopUpNetAdapter(new HttpClient(malformedHandler),
            Options.Create(new BillerOptions()));
        var malformedResult = await malformed.PayAsync(new BillerPaymentRequest(
            "PL-1", "01012345678", 100m, "http://topupnet-mock:8080", 10));
        Assert.True(malformedResult.IsTimedOut);

        var unknownHandler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":"Unexpected","providerReference":"TU-X"}""")
        }));
        var unknown = new TopUpNetAdapter(new HttpClient(unknownHandler),
            Options.Create(new BillerOptions()));
        var unknownResult = await unknown.PayAsync(new BillerPaymentRequest(
            "PL-1", "01012345678", 100m, "http://topupnet-mock:8080", 10));
        Assert.True(unknownResult.IsPending);
        Assert.Equal("TU-X", unknownResult.BillerReference);
    }

    [Fact]
    public void TopUpNet_CallbackVerifier_ValidatesBodyAndSignature()
    {
        var credentials = new BillerCredentials
        {
            KeyId = "paylink-dev",
            Secret = "topup-secret"
        };
        var body = """{"paymentRef":"PL-1","status":"Paid"}""";
        var signature = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(credentials.Secret),
            Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        Assert.True(TopUpNetAdapter.VerifyCallback(body, "paylink-dev", signature, credentials));
        Assert.False(TopUpNetAdapter.VerifyCallback(
            body + " ",
            "paylink-dev",
            signature,
            credentials));
    }

    [Fact]
    public void Factory_RejectsUnknownBillerAndSupportsThrowawayAdapter()
    {
        var throwaway = new ThrowawayAdapter();
        var factory = new BillerAdapterFactory([throwaway]);

        Assert.Same(throwaway, factory.GetAdapter(new PayLink.Contracts.BillerServiceInfo(
            Guid.NewGuid(), "throwaway", Guid.NewGuid(), "Throwaway",
            PayLink.Contracts.BillerProtocol.RestJson,
            "http://throwaway", 10, PayLink.Contracts.ServiceCategory.Electricity,
            1m, 100m, true, null, [])));

        Assert.Throws<NotSupportedException>(() => factory.GetAdapter(new PayLink.Contracts.BillerServiceInfo(
            Guid.NewGuid(), "unknown", Guid.NewGuid(), "Unknown",
            PayLink.Contracts.BillerProtocol.RestJson,
            "http://unknown", 10, PayLink.Contracts.ServiceCategory.Electricity,
            1m, 100m, true, null, [])));
    }

    private sealed class ThrowawayAdapter : IBillerAdapter
    {
        public string BillerCode => "Throwaway";
        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillerInquiryResult(true, 1m, null, null, null));
        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(BillerPaymentResult.Success("throwaway"));
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }
}
