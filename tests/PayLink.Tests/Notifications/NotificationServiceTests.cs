using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PayLink.Notifications.Domain;
using PayLink.Notifications.Persistence;
using PayLink.Notifications.Providers;
using PayLink.Notifications.Services;
using PayLink.Tests.TestSupport;

namespace PayLink.Tests.Notifications;

public class NotificationServiceTests
{
    private readonly NotificationsDbContext _db;
    private readonly ProviderSwitch _providers = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly NotificationService _service;

    public NotificationServiceTests()
    {
        var options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new NotificationsDbContext(options);
        SeedTemplates();

        var providers = Enum.GetValues<NotificationChannel>()
            .Select(channel => (INotificationProvider)new MockNotificationProvider(channel, _providers, NullLogger<MockNotificationProvider>.Instance))
            .ToList();

        _service = new NotificationService(
            _db,
            providers,
            Options.Create(new NotificationOptions { MaxAttempts = 4, RetryDelaySeconds = 30 }),
            _clock,
            NullLogger<NotificationService>.Instance);
    }

    private void SeedTemplates()
    {
        _db.MessageTemplates.AddRange(
            new MessageTemplate { Code = "C_SMS", Channel = NotificationChannel.Sms, Event = NotificationEvent.Completed, Text = "Payment {reference} of {amount} EGP to {biller} completed." },
            new MessageTemplate { Code = "C_PUSH", Channel = NotificationChannel.Push, Event = NotificationEvent.Completed, Text = "Completed {reference}" },
            new MessageTemplate { Code = "F_SMS", Channel = NotificationChannel.Sms, Event = NotificationEvent.Failed, Text = "Payment {reference} failed. Reason: {reason}." },
            new MessageTemplate { Code = "F_PUSH", Channel = NotificationChannel.Push, Event = NotificationEvent.Failed, Text = "Failed {reference}" },
            new MessageTemplate { Code = "P_SMS", Channel = NotificationChannel.Sms, Event = NotificationEvent.Processing, Text = "Payment {reference} is being processed." },
            new MessageTemplate { Code = "P_PUSH", Channel = NotificationChannel.Push, Event = NotificationEvent.Processing, Text = "Processing {reference}" });
        _db.SaveChanges();
    }

    private static PaymentNotice Notice(NotificationEvent kind = NotificationEvent.Completed, Guid? eventId = null, string? reason = null) =>
        new(eventId ?? Guid.NewGuid(), kind, Guid.NewGuid(), Guid.NewGuid(), "01012345678", "PL-1001", "ELECTROCO", 350.00m, reason);

    private Task<Notification> Sms() => _db.Notifications.SingleAsync(n => n.Channel == NotificationChannel.Sms);

    [Fact]
    public async Task CompletedPayment_SendsAnSmsAndAPushMessage()
    {
        var handled = await _service.HandleAsync(Notice());

        Assert.True(handled);
        var all = await _db.Notifications.ToListAsync();
        Assert.Equal(2, all.Count);
        Assert.All(all, n => Assert.Equal(NotificationStatus.Delivered, n.Status));
        var sms = await Sms();
        Assert.Equal("01012345678", sms.Recipient);
        Assert.Equal("Payment PL-1001 of 350.00 EGP to ELECTROCO completed.", sms.Body);
    }

    [Fact]
    public async Task FailedPayment_TellsTheCustomerTheReason()
    {
        await _service.HandleAsync(Notice(NotificationEvent.Failed, reason: "Invalid meter number"));

        var sms = await Sms();
        Assert.Equal("Payment PL-1001 failed. Reason: Invalid meter number.", sms.Body);
    }

    [Fact]
    public async Task UnknownPayment_SendsAProcessingMessage()
    {
        await _service.HandleAsync(Notice(NotificationEvent.Processing));

        var sms = await Sms();
        Assert.Contains("being processed", sms.Body);
    }

    [Fact]
    public async Task TheSameEventTwice_IsHandledOnce()
    {
        var eventId = Guid.NewGuid();

        Assert.True(await _service.HandleAsync(Notice(eventId: eventId)));
        Assert.False(await _service.HandleAsync(Notice(eventId: eventId)));

        Assert.Equal(2, await _db.Notifications.CountAsync());
    }

    [Fact]
    public async Task SmsProviderDown_SmsIsPendingForRetryAndPushStillGoesOut()
    {
        _providers.SetDown(NotificationChannel.Sms, true);

        await _service.HandleAsync(Notice());

        var sms = await Sms();
        Assert.Equal(NotificationStatus.Pending, sms.Status);
        Assert.Equal(1, sms.Attempts);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddSeconds(30), sms.NextRetryAt);
        var push = await _db.Notifications.SingleAsync(n => n.Channel == NotificationChannel.Push);
        Assert.Equal(NotificationStatus.Delivered, push.Status);
    }

    [Fact]
    public async Task Retry_BeforeTheRetryTime_DoesNothing()
    {
        _providers.SetDown(NotificationChannel.Sms, true);
        await _service.HandleAsync(Notice());

        var tried = await _service.RetryDueAsync();

        Assert.Equal(0, tried);
    }

    [Fact]
    public async Task AfterThreeFailedRetries_TheMessageIsUndelivered()
    {
        _providers.SetDown(NotificationChannel.Sms, true);
        await _service.HandleAsync(Notice());

        for (var retry = 1; retry <= 3; retry++)
        {
            _clock.Advance(TimeSpan.FromSeconds(31));
            await _service.RetryDueAsync();
        }

        var sms = await Sms();
        Assert.Equal(NotificationStatus.Undelivered, sms.Status);
        Assert.Equal(4, sms.Attempts);
        Assert.Null(sms.NextRetryAt);

        // Nothing is tried again after that.
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await _service.RetryDueAsync());
    }

    [Fact]
    public async Task WhenTheProviderComesBack_TheRetryDelivers()
    {
        _providers.SetDown(NotificationChannel.Sms, true);
        await _service.HandleAsync(Notice());

        _providers.SetDown(NotificationChannel.Sms, false);
        _clock.Advance(TimeSpan.FromSeconds(31));
        await _service.RetryDueAsync();

        var sms = await Sms();
        Assert.Equal(NotificationStatus.Delivered, sms.Status);
        Assert.Equal(2, sms.Attempts);
    }
}
