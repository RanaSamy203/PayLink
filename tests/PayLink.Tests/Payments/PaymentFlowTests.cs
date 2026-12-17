using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Api.Modules.Payments;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.Payments.Ports;
using PayLink.Contracts;
using PayLink.Tests.TestSupport;

namespace PayLink.Tests.Payments;

public sealed class PaymentFlowTests
{
    [Fact]
    public async Task Inquiry_SuccessMapsBillerResultAndFee()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var adapter = new FakeAdapter(BillerPaymentResult.Success("BILLER-1"));
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(adapter), new RecordingEventBus(), clock);

        var result = await service.InquireAsync(new BillInquiryRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), "123456"));
        var json = System.Text.Json.JsonSerializer.Serialize(result);

        Assert.Contains("\"amount\":100", json);
        Assert.Contains("\"fee\":2", json);
        Assert.Contains("\"total\":102", json);
        Assert.Contains("\"customerLabel\":\"Test\"", json);
        Assert.Contains("\"status\":\"Found\"", json);
    }

    [Theory]
    [InlineData("not-a-meter", "Meter number is not valid.")]
    [InlineData("", "Meter number is not valid.")]
    public async Task Inquiry_InvalidMeterAccount_IsRejected(string accountRef, string expected)
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
            new RecordingEventBus(), clock);

        var ex = await Assert.ThrowsAsync<PaymentException>(() => service.InquireAsync(
            new BillInquiryRequest(catalog.Service.ServiceId, Guid.NewGuid(), accountRef)));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public async Task Inquiry_UnknownService_IsNotFound()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
            new RecordingEventBus(), clock);

        var ex = await Assert.ThrowsAsync<PaymentException>(() => service.InquireAsync(
            new BillInquiryRequest(Guid.NewGuid(), Guid.NewGuid(), "123456")));

        Assert.Equal(404, ex.StatusCode);
        Assert.Equal("The selected biller service is not available.", ex.Message);
    }

    [Fact]
    public async Task Inquiry_TimedOutAndNotFoundAreMapped()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var timedCatalog = new FakeCatalog(CreateService());
        var timedAdapter = new StubbedBillerAdapter(
            new BillerInquiryResult(false, 0m, null, null, null, true));
        var timed = CreateService(db, timedCatalog, new RecordingWallet(success: true),
            new FakeFactory(timedAdapter), new RecordingEventBus(), clock);

        var timeout = await Assert.ThrowsAsync<PaymentException>(() => timed.InquireAsync(
            new BillInquiryRequest(timedCatalog.Service.ServiceId, Guid.NewGuid(), "123456")));
        Assert.Equal(504, timeout.StatusCode);
        Assert.Equal("The biller timed out.", timeout.Message);

        var missingAdapter = new StubbedBillerAdapter(
            new BillerInquiryResult(false, 0m, null, null, "Meter was not found."));
        var missing = CreateService(db, timedCatalog, new RecordingWallet(success: true),
            new FakeFactory(missingAdapter), new RecordingEventBus(), clock);
        var notFound = await Assert.ThrowsAsync<PaymentException>(() => missing.InquireAsync(
            new BillInquiryRequest(timedCatalog.Service.ServiceId, Guid.NewGuid(), "123456")));
        Assert.Equal(404, notFound.StatusCode);
        Assert.Equal("Meter was not found.", notFound.Message);
    }

    [Fact]
    public async Task Inquiry_ServiceWithoutInquiry_IsRejected()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService(supportsInquiry: false));
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
            new RecordingEventBus(), clock);

        var ex = await Assert.ThrowsAsync<PaymentException>(() => service.InquireAsync(
            new BillInquiryRequest(catalog.Service.ServiceId, Guid.NewGuid(), "123456")));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("This service does not support inquiry.", ex.Message);
    }

    [Fact]
    public async Task Submit_InvalidRequest_IsRejected()
    {
        var cases = new[]
        {
            ("", 100m),
            ("idem", 0m),
            ("idem", 1.001m),
            (new string('x', 129), 100m)
        };

        foreach (var (idempotencyKey, amount) in cases)
        {
            await using var db = CreateDb();
            var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
            var catalog = new FakeCatalog(CreateService());
            var service = CreateService(db, catalog, new RecordingWallet(success: true),
                new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
                new RecordingEventBus(), clock);

            await Assert.ThrowsAsync<PaymentException>(() => service.SubmitAsync(
                new PaymentRequest(catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", amount, idempotencyKey)));
        }
    }

    [Fact]
    public async Task Submit_SuccessfulBillerCompletesPaymentAndPublishesEvent()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var wallet = new RecordingWallet(success: true);
        var events = new RecordingEventBus();
        var service = CreateService(db, catalog, wallet,
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("EC-1"))),
            events, clock);

        var result = await service.SubmitAsync(new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", 100m, "success-idem"));

        Assert.Equal(PaymentStatus.Completed, result.Payment.Status);
        Assert.Equal("EC-1", result.Payment.BillerReference);
        Assert.Contains(events.Events, e => e is PaymentCompletedEvent);
    }

    [Fact]
    public async Task Submit_BillerDeclineRefundsAndPublishesFailure()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var wallet = new RecordingWallet(success: true);
        var events = new RecordingEventBus();
        var service = CreateService(db, catalog, wallet,
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Declined("Provider declined"))),
            events, clock);

        var result = await service.SubmitAsync(new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", 100m, "decline-idem"));

        Assert.Equal(PaymentStatus.Refunded, result.Payment.Status);
        Assert.Equal("Provider declined", result.Payment.FailureReason);
        Assert.Contains(events.Events, e => e is PaymentFailedEvent);
    }

    [Fact]
    public async Task Submit_BillerExceptionMapsToUnknownAndSchedulesRetry()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var events = new RecordingEventBus();
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(new ThrowingAdapter()), events, clock);

        var result = await service.SubmitAsync(new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", 100m, "timeout-idem"));

        Assert.Equal(PaymentStatus.Unknown, result.Payment.Status);
        Assert.NotNull(result.Payment.NextRetryAt);
        Assert.Contains(events.Events, e => e is PaymentUnknownEvent);
    }

    [Fact]
    public async Task Submit_IdempotencyKeyReuseWithDifferentData_IsConflict()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var customerId = Guid.NewGuid();
        var wallet = new RecordingWallet(success: false, rejectionReason: "funds");
        var service = CreateService(db, catalog, wallet,
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
            new RecordingEventBus(), clock);
        var first = new PaymentRequest(catalog.Service.ServiceId, customerId, null, "123456", 100m, "shared-key");

        await service.SubmitAsync(first);
        var conflict = new PaymentRequest(catalog.Service.ServiceId, customerId, null, "123456", 50m, "shared-key");
        var ex = await Assert.ThrowsAsync<PaymentException>(() => service.SubmitAsync(conflict));

        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task HardCase1_SamePaymentTwice_Sequential_ReplaysRejectedPayment()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var wallet = new RecordingWallet(success: false, rejectionReason: "insufficient funds");
        var adapter = new FakeAdapter(BillerPaymentResult.Success("BILLER-1"));
        var factory = new FakeFactory(adapter);
        var events = new RecordingEventBus();
        var service = CreateService(db, catalog, wallet, factory, events, clock);

        var request = new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", 100m, "idem-1");

        var first = await service.SubmitAsync(request);
        var second = await service.SubmitAsync(request);

        Assert.False(first.Replay);
        Assert.True(second.Replay);
        Assert.Equal(first.Payment.Id, second.Payment.Id);
        Assert.Equal(PaymentStatus.Rejected, second.Payment.Status);
        Assert.Equal(1, await db.Payments.CountAsync());
        Assert.Equal(1, wallet.HoldCalls);
        Assert.Equal(0, adapter.PayCalls);
        Assert.Contains(events.Events, e => e is PaymentFailedEvent failed &&
            failed.Reason == "insufficient funds");
    }

    [Fact]
    public async Task Bug1_FraudRejectCreatesPersistedRejectedPaymentAndReplay()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService(minAmount: 50m, maxAmount: 50m));
        var wallet = new RecordingWallet(success: true);
        var adapter = new FakeAdapter(BillerPaymentResult.Success("BILLER-1"));
        var events = new RecordingEventBus();
        var service = CreateService(db, catalog, wallet, new FakeFactory(adapter), events, clock);
        var request = new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), null, "123456", 1m, "fraud-idem");

        var first = await service.SubmitAsync(request);
        var second = await service.SubmitAsync(request);

        Assert.Equal(PaymentStatus.Rejected, first.Payment.Status);
        Assert.True(second.Replay);
        Assert.Equal(first.Payment.Id, second.Payment.Id);
        Assert.Equal(1, await db.Payments.CountAsync());
    }

    [Fact]
    public async Task FR17_AgentIdReachesHoldRequest()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var catalog = new FakeCatalog(CreateService());
        var wallet = new RecordingWallet(success: false, rejectionReason: "limits");
        var agentId = Guid.NewGuid();
        var service = CreateService(db, catalog, wallet, new FakeFactory(new FakeAdapter(
            BillerPaymentResult.Success("BILLER-1"))), new RecordingEventBus(), clock);

        await service.SubmitAsync(new PaymentRequest(
            catalog.Service.ServiceId, Guid.NewGuid(), agentId, "123456", 100m, "agent-idem"));

        Assert.Equal(agentId, wallet.LastHold?.AgentId);
    }

    [Fact]
    public async Task FR21_BlockedAccountRejectsNextPayment()
    {
        await using var db = CreateDb();
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var customerId = Guid.NewGuid();
        db.AccountBlocks.Add(new AccountBlock
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            BlockedUntil = null,
            Reason = "Support block",
            Kind = "MANUAL",
            CreatedAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();

        var catalog = new FakeCatalog(CreateService());
        var service = CreateService(db, catalog, new RecordingWallet(success: true),
            new FakeFactory(new FakeAdapter(BillerPaymentResult.Success("BILLER-1"))),
            new RecordingEventBus(), clock);

        var result = await service.SubmitAsync(new PaymentRequest(
            catalog.Service.ServiceId, customerId, null, "123456", 100m, "blocked-idem"));

        Assert.Equal(PaymentStatus.Rejected, result.Payment.Status);
        Assert.Equal("Your account is blocked. Please contact support.",
            result.Payment.FailureReason);
    }

    private static PaymentDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new PaymentDbContext(options);
    }

    private static BillerServiceInfo CreateService(
        decimal minAmount = 1m, decimal maxAmount = 1000m, bool supportsInquiry = true) => new(
            Guid.Parse("C1000000-0000-0000-0000-000000000001"),
            "Test",
            Guid.NewGuid(),
            "ElectroCo",
            BillerProtocol.RestJson,
            "http://electroco-mock:8080",
            10,
            ServiceCategory.Electricity,
            minAmount,
            maxAmount,
            supportsInquiry,
            null,
            [new InputFieldInfo("meter_number", "Meter number", @"^[0-9]{6,12}$", true)]);

    private static PaymentService CreateService(
        PaymentDbContext db,
        FakeCatalog catalog,
        IWallet wallet,
        IBillerAdapterFactory factory,
        IEventBus events,
        TimeProvider clock) => new(
            db,
            catalog,
            factory,
            wallet,
            new FakeFeeCalculator(),
            events,
            new StaticContacts(),
            Options.Create(new PaymentOptions()),
            clock,
            NullLogger<PaymentService>.Instance);

    private sealed class StaticContacts : ICustomerContacts
    {
        public Task<string> GetPhoneAsync(Guid customerId, CancellationToken cancellationToken = default) =>
            Task.FromResult("");
    }

    private sealed class FakeFeeCalculator : IFeeCalculator
    {
        public Task<decimal> CalculateAsync(BillerServiceInfo service, decimal amount, CancellationToken ct = default) =>
            Task.FromResult(2m);
    }

    private sealed class FakeCatalog(BillerServiceInfo service) : IBillerCatalog
    {
        public BillerServiceInfo Service { get; } = service;
        public Task<IReadOnlyList<BillerServiceInfo>> GetActiveServicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BillerServiceInfo>>([Service]);
        public Task<BillerServiceInfo?> GetServiceAsync(Guid serviceId, CancellationToken ct = default) =>
            Task.FromResult(serviceId == Service.ServiceId ? Service : null);
    }

    private sealed class RecordingWallet(bool success, string? rejectionReason = null) : IWallet
    {
        public int HoldCalls { get; private set; }
        public HoldRequest? LastHold { get; private set; }
        public Task<WalletBalance> GetBalanceAsync(Guid walletId, CancellationToken ct = default) =>
            Task.FromResult(new WalletBalance(100m, 0m));
        public Task<HoldResult> HoldAsync(HoldRequest request, CancellationToken ct = default)
        {
            HoldCalls++;
            LastHold = request;
            return Task.FromResult(new HoldResult(success, rejectionReason));
        }
        public Task CompleteAsync(Guid paymentId, CancellationToken ct = default) => Task.CompletedTask;
        public Task ReleaseAsync(Guid paymentId, string reason, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeAdapter(BillerPaymentResult result) : IBillerAdapter
    {
        public string BillerCode => "ElectroCo";
        public int PayCalls { get; private set; }
        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillerInquiryResult(true, 100m, "Test", "I-1", null));
        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
        {
            PayCalls++;
            return Task.FromResult(result);
        }
    }

    private sealed class StubbedBillerAdapter(BillerInquiryResult inquiry) : IBillerAdapter
    {
        public string BillerCode => "ElectroCo";
        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(inquiry);
        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(BillerPaymentResult.Success("stub"));
    }

    private sealed class ThrowingAdapter : IBillerAdapter
    {
        public string BillerCode => "ElectroCo";
        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BillerInquiryResult(true, 100m, "Test", "I-1", null));
        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("Biller unavailable");
    }

    private sealed class FakeFactory(IBillerAdapter adapter) : IBillerAdapterFactory
    {
        public IBillerAdapter GetAdapter(BillerServiceInfo service) => adapter;
    }

    private sealed class RecordingEventBus : IEventBus
    {
        public List<IntegrationEvent> Events { get; } = [];
        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct = default) where TEvent : IntegrationEvent
        {
            Events.Add(@event);
            return Task.CompletedTask;
        }
        public Task SubscribeAsync<TEvent>(string subscriberName, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default)
            where TEvent : IntegrationEvent => Task.CompletedTask;
    }
}
