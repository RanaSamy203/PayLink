using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        // Customer side (FR-7): active billers and the fields each service needs.
        var catalog = app.MapGroup("/api/catalog").WithTags("Biller Catalog");

        catalog.MapGet("/services", async (IBillerCatalog billerCatalog, CancellationToken ct) =>
            Results.Ok(await billerCatalog.GetActiveServicesAsync(ct)));

        catalog.MapGet("/services/{serviceId:guid}", async (Guid serviceId, IBillerCatalog billerCatalog, CancellationToken ct) =>
        {
            var service = await billerCatalog.GetServiceAsync(serviceId, ct);
            return service is null
                ? Results.NotFound(new { error = "The service is not available." })
                : Results.Ok(service);
        });

        // Admin side (FR-6). The actor comes from the X-Actor-Id header until the Accounts module provides authentication.
        var admin = app.MapGroup("/api/admin/catalog").WithTags("Biller Catalog (admin)");

        admin.MapGet("/billers", async (CatalogAdminService service, CancellationToken ct) =>
            Results.Ok(await service.ListBillersAsync(ct)));

        admin.MapPost("/billers", (BillerRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () =>
            {
                var biller = await service.CreateBillerAsync(request, Actor(http), ct);
                return Results.Created($"/api/admin/catalog/billers/{biller.Id}", biller);
            }));

        admin.MapPut("/billers/{billerId:guid}", (Guid billerId, BillerUpdateRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () => Results.Ok(await service.UpdateBillerAsync(billerId, request, Actor(http), ct))));

        admin.MapPut("/billers/{billerId:guid}/status", (Guid billerId, StatusRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () => Results.Ok(await service.SetBillerActiveAsync(billerId, request, Actor(http), ct))));

        admin.MapPost("/billers/{billerId:guid}/services", (Guid billerId, ServiceRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () =>
            {
                var created = await service.CreateServiceAsync(billerId, request, Actor(http), ct);
                return Results.Created($"/api/catalog/services/{created.Id}", created);
            }));

        admin.MapPut("/services/{serviceId:guid}", (Guid serviceId, ServiceRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () => Results.Ok(await service.UpdateServiceAsync(serviceId, request, Actor(http), ct))));

        admin.MapPut("/services/{serviceId:guid}/status", (Guid serviceId, StatusRequest request, HttpContext http, CatalogAdminService service, CancellationToken ct) =>
            RunAsync(async () => Results.Ok(await service.SetServiceActiveAsync(serviceId, request, Actor(http), ct))));

        return app;
    }

    private static Guid Actor(HttpContext http) =>
        Guid.TryParse(http.Request.Headers["X-Actor-Id"].ToString(), out var actor) ? actor : Guid.Empty;

    private static async Task<IResult> RunAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (CatalogException ex)
        {
            return ex.Kind switch
            {
                CatalogErrorKind.NotFound => Results.NotFound(new { error = ex.Message }),
                CatalogErrorKind.Conflict => Results.Conflict(new { error = ex.Message }),
                _ => Results.BadRequest(new { error = ex.Message, details = ex.Errors }),
            };
        }
    }
}
