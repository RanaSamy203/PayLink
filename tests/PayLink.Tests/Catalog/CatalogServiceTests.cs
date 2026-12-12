using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.Catalog;
using PayLink.Contracts;
using PayLink.Infrastructure.Messaging;

namespace PayLink.Tests.Catalog;

public class CatalogServiceTests
{
    private readonly CatalogDbContext _db;
    private readonly CatalogAdminService _admin;
    private readonly CatalogQueries _queries;
    private readonly List<AdminActionPerformedEvent> _auditEvents = [];

    public CatalogServiceTests()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new CatalogDbContext(options);

        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        bus.SubscribeAsync<AdminActionPerformedEvent>("test", (e, _) =>
        {
            _auditEvents.Add(e);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

        _admin = new CatalogAdminService(_db, bus, TimeProvider.System, NullLogger<CatalogAdminService>.Instance);
        _queries = new CatalogQueries(_db);
    }

    private static BillerRequest NewBiller(string code = "ELECTROCO") =>
        new(code, "ElectroCo", BillerProtocol.RestJson, "http://electroco-mock:8080", 10, "Onboarding");

    private static ServiceRequest NewService(string name = "Electricity bill") => new(
        name,
        ServiceCategory.Electricity,
        5.00m,
        10000.00m,
        true,
        null,
        [new InputFieldRequest("meter_number", "Meter number", "^[0-9]{6,12}$")],
        "Onboarding");

    [Fact]
    public async Task CreateBiller_SavesItAndPublishesAnAuditEvent()
    {
        var actor = Guid.NewGuid();

        var biller = await _admin.CreateBillerAsync(NewBiller("electroco"), actor);

        Assert.Equal("ELECTROCO", biller.Code);
        Assert.True(biller.Active);
        var audit = Assert.Single(_auditEvents);
        Assert.Equal("BILLER_CREATED", audit.Action);
        Assert.Equal(actor, audit.ActorId);
        Assert.Equal(biller.Id, audit.EntityId);
        Assert.Equal("Onboarding", audit.Reason);
    }

    [Fact]
    public async Task CreateBiller_WithTheSameCode_IsAConflict()
    {
        await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);

        var ex = await Assert.ThrowsAsync<CatalogException>(() => _admin.CreateBillerAsync(NewBiller("ElectroCo"), Guid.Empty));

        Assert.Equal(CatalogErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public async Task CreateBiller_WithInvalidData_IsRejectedAndNothingIsPublished()
    {
        var request = NewBiller() with { BaseUrl = "not a url" };

        var ex = await Assert.ThrowsAsync<CatalogException>(() => _admin.CreateBillerAsync(request, Guid.Empty));

        Assert.Equal(CatalogErrorKind.Validation, ex.Kind);
        Assert.NotEmpty(ex.Errors);
        Assert.Empty(_auditEvents);
        Assert.Empty(await _db.Billers.ToListAsync());
    }

    [Fact]
    public async Task CreateService_ForAnUnknownBiller_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<CatalogException>(() => _admin.CreateServiceAsync(Guid.NewGuid(), NewService(), Guid.Empty));

        Assert.Equal(CatalogErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public async Task ActiveServices_ContainTheServiceWithItsRequiredFields()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);
        var service = await _admin.CreateServiceAsync(biller.Id, NewService(), Guid.Empty);

        var services = await _queries.GetActiveServicesAsync();

        var info = Assert.Single(services);
        Assert.Equal(service.Id, info.ServiceId);
        Assert.Equal("ELECTROCO", info.BillerCode);
        Assert.Equal(BillerProtocol.RestJson, info.Protocol);
        Assert.Equal("meter_number", Assert.Single(info.RequiredFields).Name);
    }

    [Fact]
    public async Task DisablingABiller_HidesItsServices()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);
        var service = await _admin.CreateServiceAsync(biller.Id, NewService(), Guid.Empty);

        await _admin.SetBillerActiveAsync(biller.Id, new StatusRequest(false, "Contract ended"), Guid.Empty);

        Assert.Empty(await _queries.GetActiveServicesAsync());
        Assert.Null(await _queries.GetServiceAsync(service.Id));
    }

    [Fact]
    public async Task DisablingAService_HidesOnlyThatService()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);
        var first = await _admin.CreateServiceAsync(biller.Id, NewService("Electricity bill"), Guid.Empty);
        var second = await _admin.CreateServiceAsync(biller.Id, NewService("Street lighting"), Guid.Empty);

        await _admin.SetServiceActiveAsync(first.Id, new StatusRequest(false, "Withdrawn"), Guid.Empty);

        var remaining = Assert.Single(await _queries.GetActiveServicesAsync());
        Assert.Equal(second.Id, remaining.ServiceId);
    }

    [Fact]
    public async Task Disabling_RequiresAReason()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);

        var ex = await Assert.ThrowsAsync<CatalogException>(() => _admin.SetBillerActiveAsync(biller.Id, new StatusRequest(false, " "), Guid.Empty));

        Assert.Equal(CatalogErrorKind.Validation, ex.Kind);
    }

    [Fact]
    public async Task SettingTheSameStatusAgain_PublishesNoNewAuditEvent()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);
        _auditEvents.Clear();

        await _admin.SetBillerActiveAsync(biller.Id, new StatusRequest(true, "Already active"), Guid.Empty);

        Assert.Empty(_auditEvents);
    }

    [Fact]
    public async Task UpdateService_ReplacesTheInputFields()
    {
        var biller = await _admin.CreateBillerAsync(NewBiller(), Guid.Empty);
        var service = await _admin.CreateServiceAsync(biller.Id, NewService(), Guid.Empty);

        var update = NewService() with
        {
            InputFields = [new InputFieldRequest("account_number", "Account number"), new InputFieldRequest("meter_number", "Meter number")],
        };
        await _admin.UpdateServiceAsync(service.Id, update, Guid.Empty);

        var info = await _queries.GetServiceAsync(service.Id);
        Assert.NotNull(info);
        Assert.Equal(new[] { "account_number", "meter_number" }, info.RequiredFields.Select(f => f.Name).Order().ToArray());
    }

    [Fact]
    public async Task GetService_ReturnsNullForAnUnknownId()
    {
        Assert.Null(await _queries.GetServiceAsync(Guid.NewGuid()));
    }
}
