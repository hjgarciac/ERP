using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <summary>
/// Valida una operación con lo que saben otros módulos. Va antes de la transacción del documento: dentro de ella, con saldos
/// bloqueados, no se pide ninguna otra conexión.
/// </summary>
internal sealed class StockPreparation(
    ICatalogProductsApi catalog, IOrganizationDirectory organization, NegativeStockPolicy negatives, IParameters parameters, TimeProvider clock)
{
    private const int CostDecimals = 8;
    private const decimal CostBound = 10_000_000_000_000_000m;

    public async Task<Result<IPreparedStock>> PrepareAsync(StockRequest request, CancellationToken cancellationToken)
    {
        if (request.ExpiresAt <= clock.GetUtcNow())
        {
            return Result.Failure<IPreparedStock>(InventoryErrors.ReservationExpiryInvalid);
        }

        var facts = await ReadAsync(request, cancellationToken);
        var scopes = await ReadCostScopesAsync(facts, cancellationToken);
        var lines = new List<PreparedLine>(request.Lines.Count);
        var serials = new HashSet<(Guid ProductId, string Number)>();
        var decisions = new Dictionary<(Guid ProductId, Guid WarehouseId), NegativeStockDecision>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var prepared = Prepare(request, i, facts);
            if (prepared.IsFailure)
            {
                return Fail(prepared.Error, i, facts);
            }

            var line = prepared.Value;
            var origin = facts.Warehouses[line.Place.WarehouseId];
            if (request.PostingDate is { } date && scopes.MaxBackdateDays[origin.CompanyId] is > 0 and var days &&
                date < origin.Today.AddDays(-days))
            {
                return Fail(InventoryErrors.PostingDateTooOld.With("maxDays", days), i, facts);
            }

            line = line with
            {
                Cost = new CostScope(origin.CompanyId, scopes.ByWarehouse[origin.CompanyId]),
                ToCost = line.To is { } to
                    ? new CostScope(facts.Warehouses[to.WarehouseId].CompanyId, scopes.ByWarehouse[facts.Warehouses[to.WarehouseId].CompanyId])
                    : null,
            };
            if (line.Serials.FirstOrDefault(s => !serials.Add((line.Product.Id, s))) is { } repeated)
            {
                return Fail(InventoryErrors.SerialDuplicated.With("serial", repeated), i, facts);
            }

            if (request.Operation is StockOperation.Issue or StockOperation.Transfer)
            {
                var key = (line.Product.Id, line.Place.WarehouseId);
                if (!decisions.TryGetValue(key, out var decision))
                {
                    var decided = await negatives.DecideAsync(
                        line.Product, facts.Warehouses[line.Place.WarehouseId], line.PostingDate, cancellationToken);
                    if (decided.IsFailure)
                    {
                        return Result.Failure<IPreparedStock>(decided.Error);
                    }

                    decisions[key] = decision = decided.Value;
                }

                line = line with { AllowNegative = decision.IsAllowed, RuleSetId = decision.RuleSetId };
            }

            lines.Add(line);
        }

        return Result.Success<IPreparedStock>(
            new PreparedStock(request.Operation, request.Source, request.Kind, request.ExpiresAt, lines));
    }

    private static Result<IPreparedStock> Fail(Error error, int index, Facts facts)
    {
        error = error.With("line", index + 1);
        return Result.Failure<IPreparedStock>(
            facts.Products.TryGetValue(facts.Request.Lines[index].ProductId, out var product) ? error.With("sku", product.Sku) : error);
    }

    private static Result<PreparedLine> Prepare(StockRequest request, int index, Facts facts)
    {
        var line = request.Lines[index];
        if (line.Quantity <= 0)
        {
            return Fail(InventoryErrors.QuantityInvalid);
        }

        if (!facts.Products.TryGetValue(line.ProductId, out var product))
        {
            return Fail(InventoryErrors.ProductNotFound);
        }

        if (product.Type != ProductType.Stockable || product.HasVariants)
        {
            return Fail(InventoryErrors.ProductNotStockable);
        }

        if (facts.Quantities[index].IsFailure)
        {
            return Fail(facts.Quantities[index].Error);
        }

        var entersHere = request.Operation is StockOperation.Receive or StockOperation.Reserve;
        if ((facts.CheckPlace(line.Place, entersHere) ?? CheckDestination(request.Operation, line, facts)) is { } placeError)
        {
            return Fail(placeError);
        }

        var isReceipt = request.Operation == StockOperation.Receive;
        // Un ajuste que entra sin costo lo toma del promedio vigente.
        var costOptional = isReceipt && request.Kind == MovementKind.Adjustment && line.UnitCost is null;
        if (isReceipt ? !costOptional && !IsCost(line.UnitCost) : line.UnitCost is not null)
        {
            return Fail(InventoryErrors.UnitCostInvalid);
        }

        var warehouse = facts.Warehouses[line.Place.WarehouseId];
        if (request.PostingDate > warehouse.Today)
        {
            return Fail(InventoryErrors.PostingDateInFuture);
        }

        if (line.ReservationId is not null && request.Operation is StockOperation.Receive or StockOperation.Reserve)
        {
            throw new ArgumentException("Solo una salida o una transferencia consume una reserva.", nameof(request));
        }

        var quantity = facts.Quantities[index].Value;
        var serials = line.Serials.Select(StockText.NormalizeNumber).ToList();
        if ((CheckLot(line, product, isReceipt) ?? CheckSerials(serials, quantity, product, request.Operation)) is { } trackingError)
        {
            return Fail(trackingError);
        }

        return Result.Success(new PreparedLine(
            index, product, warehouse.Code, line.Place, line.To, line.Quantity, line.Unit, quantity, StockText.NormalizeNumber(line.LotNumber),
            line.ExpiresOn, serials!, line.UnitCost, line.ReservationId, line.SourceLineId, request.PostingDate ?? warehouse.Today, false, null));

        static Result<PreparedLine> Fail(Error error) => Result.Failure<PreparedLine>(error);
    }

    private static Error? CheckDestination(StockOperation operation, StockLine line, Facts facts) =>
        (operation == StockOperation.Transfer) != (line.To is not null)
            ? throw new ArgumentException("Una transferencia, y solo ella, indica el destino de cada línea.", nameof(line))
            : line.To is null ? null
            : line.To == line.Place ? InventoryErrors.TransferSamePlace
            : facts.CheckPlace(line.To, enters: true);

    private static Error? CheckLot(StockLine line, ProductDto product, bool isReceipt)
    {
        var hasLot = !string.IsNullOrWhiteSpace(line.LotNumber);
        if (!product.TracksLots)
        {
            return hasLot ? InventoryErrors.LotNotAllowed : line.ExpiresOn is not null ? InventoryErrors.LotExpiryNotAllowed : null;
        }

        return StockText.NormalizeNumber(line.LotNumber) is null ? InventoryErrors.LotRequired
            : line.ExpiresOn is not null && (!isReceipt || !product.TracksExpiry) ? InventoryErrors.LotExpiryNotAllowed
            : null;
    }

    private static Error? CheckSerials(List<string?> serials, decimal quantity, ProductDto product, StockOperation operation)
    {
        if (!product.TracksSerials || operation == StockOperation.Reserve)
        {
            return serials.Count == 0 ? null : InventoryErrors.SerialsNotAllowed;
        }

        return serials.Count != quantity || serials.Contains(null) ? InventoryErrors.SerialsRequired.With("expected", quantity) : null;
    }

    private async Task<CostScopes> ReadCostScopesAsync(Facts facts, CancellationToken cancellationToken)
    {
        var byWarehouse = new Dictionary<Guid, bool>();
        var maxDays = new Dictionary<Guid, int>();
        foreach (var company in facts.Warehouses.Values.Select(w => w.CompanyId).Distinct())
        {
            var scope = ParameterScope.Company(company);
            byWarehouse[company] =
                await parameters.GetAsync(InventoryParameters.CostingScope, scope, cancellationToken) == InventoryParameters.WarehouseScope;
            maxDays[company] = await parameters.GetAsync(InventoryParameters.MaxBackdateDays, scope, cancellationToken);
        }

        return new CostScopes(byWarehouse, maxDays);
    }

    private sealed record CostScopes(IReadOnlyDictionary<Guid, bool> ByWarehouse, IReadOnlyDictionary<Guid, int> MaxBackdateDays);

    private static bool IsCost(decimal? cost) => cost is >= 0 and < CostBound && decimal.Round(cost.Value, CostDecimals) == cost;

    private async Task<Facts> ReadAsync(StockRequest request, CancellationToken cancellationToken)
    {
        var places = request.Lines.Select(l => l.Place).Concat(request.Lines.Where(l => l.To is not null).Select(l => l.To!)).ToList();
        var locations = places.Where(p => p.LocationId is not null).Select(p => p.LocationId!.Value).Distinct().ToList();
        return new Facts(
            request,
            await catalog.FindManyAsync([.. request.Lines.Select(l => l.ProductId).Distinct()], cancellationToken),
            await catalog.ToBaseQuantitiesAsync(
                [.. request.Lines.Select(l => new ProductQuantity(l.ProductId, l.Quantity, l.Unit))], cancellationToken),
            await organization.FindWarehousesAsync([.. places.Select(p => p.WarehouseId).Distinct()], cancellationToken),
            locations.Count == 0
                ? new Dictionary<Guid, LocationDto>()
                : await organization.FindLocationsAsync(locations, cancellationToken));
    }

    private sealed record Facts(
        StockRequest Request,
        IReadOnlyDictionary<Guid, ProductDto> Products,
        IReadOnlyList<Result<decimal>> Quantities,
        IReadOnlyDictionary<Guid, WarehouseDto> Warehouses,
        IReadOnlyDictionary<Guid, LocationDto> Locations)
    {
        /// <summary>De un lugar inactivo se puede sacar lo que quede; meter o reservar, no.</summary>
        public Error? CheckPlace(StockPlace place, bool enters)
        {
            if (!Warehouses.TryGetValue(place.WarehouseId, out var warehouse))
            {
                return InventoryErrors.WarehouseNotFound;
            }

            if (enters && !warehouse.IsActive)
            {
                return InventoryErrors.WarehouseInactive;
            }

            if (place.LocationId is not { } id)
            {
                return null;
            }

            return !Locations.TryGetValue(id, out var location) || location.WarehouseId != place.WarehouseId ? InventoryErrors.LocationNotFound
                : enters && !location.IsActive ? InventoryErrors.LocationInactive
                : null;
        }
    }
}
