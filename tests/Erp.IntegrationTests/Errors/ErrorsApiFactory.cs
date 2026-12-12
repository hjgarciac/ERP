using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Validation;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Errors;

/// <summary>Erp.Api con endpoints que fallan de cada forma posible y el catálogo de productos sobre el shard real.</summary>
public sealed class ErrorsApiFactory(PostgresFixture fixture) : PermissionApiFactory(MapEndpoints)
{
    public const string Prefix = "/api/v1/testing/errors";

    public static readonly Error InsufficientStock =
        Error.Conflict("inventory.insufficient_stock", "No hay existencias suficientes.").With("available", 3);

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.AddSingleton<IValidator<OrderRequest>, OrderValidator>();
        services.RemoveAll<ITenantShardResolver>();
        services.AddSingleton<ITenantShardResolver>(new SingleShard(fixture.AppConnectionString));
    }

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix);
        group.MapGet("/domain", IResult () => throw new DomainException(InsufficientStock)).RequirePermission(TestingModule.WidgetsRead);
        group.MapGet("/unexpected", IResult () => throw new InvalidOperationException("secreto interno")).RequirePermission(TestingModule.WidgetsRead);
        group.MapPost("/orders", (OrderRequest request) => Results.Ok(request.Reference))
            .RequirePermission(TestingModule.WidgetsRead)
            .WithValidation<OrderRequest>()
            .AllowWithoutIdempotency("Endpoint de prueba sin efectos.");
        group.MapPut("/products/{id:guid}", RenameAsync)
            .RequirePermission(TestingModule.WidgetsRead)
            .AllowWithoutIdempotency("Endpoint de prueba.");
    }

    private static async Task<IResult> RenameAsync(Guid id, RenameRequest request, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var product = await db.Products.SingleAsync(p => p.Id == id, cancellationToken);
        db.ExpectVersion(product, request.Version);
        product.Rename(request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(db.GetVersion(product));
    }

    private sealed class SingleShard(string connectionString) : ITenantShardResolver
    {
        public ValueTask<TenantResolution> ResolveAsync(Guid tenantId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(TenantResolution.Active(new TenantShard(PostgresFixture.Shard1, connectionString, TenantDatabaseKind.Shared)));
    }
}

public sealed record RenameRequest(string Name, uint Version);

public sealed record OrderRequest(string? Reference, IReadOnlyList<OrderLine> Lines);

public sealed record OrderLine(decimal Quantity);

internal sealed class OrderValidator : AbstractValidator<OrderRequest>
{
    public OrderValidator()
    {
        RuleFor(o => o.Reference).NotEmpty().MaximumLength(5);
        RuleForEach(o => o.Lines).ChildRules(line =>
            line.RuleFor(l => l.Quantity).GreaterThan(0).WithErrorCode("testing.order.quantity_not_positive"));
    }
}
