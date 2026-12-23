using System.Data.Common;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Efecto que solo revisa: si pasa, no hay nada que aplicar.</summary>
internal sealed class NothingToApply : IPreparedEffect
{
    public static readonly NothingToApply Instance = new();

    public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());
}

/// <summary>
/// Descuento contra el límite del rol de quien emite (<see cref="StandardLimits.MaxDiscountPercent"/>, en la sucursal). Si no
/// alcanza, el documento necesita una aprobación que cubra el descuento, salvo que venga de documentos emitidos que ya tenían
/// al menos ese descuento (una factura desde un pedido aprobado no se vuelve a aprobar).
/// </summary>
internal sealed class DiscountCheckEffect(ISalesStore details, SalesApprovals approvals, IAccessControl access)
    : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => SalesTypes.Owns(type);

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var required = await approvals.RequiredDiscountAsync(document, cancellationToken);
        if (required == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var allowed = await access.AuthorizeValueAsync(
            SalesAccess.CreatePermission(document.DocumentType), new DataScopeRef(DataScopeKind.Branch, document.BranchId),
            StandardLimits.MaxDiscountPercent, new LimitValue(required), cancellationToken);
        if (allowed.IsSuccess ||
            (await details.ApprovalsAsync(document.Id, cancellationToken)).Any(a => a.Covers(ApprovalKind.Discount, required)) ||
            await details.SourcesAllowDiscountAsync(document, required, cancellationToken))
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        return Result.Failure<IPreparedEffect>(SalesErrors.DiscountApprovalRequired.With("required", required));
    }
}

/// <summary>
/// Una venta a crédito (pedido o factura) no puede superar el cupo disponible del cliente: según el parámetro, se bloquea o
/// necesita una aprobación por al menos ese importe. Se revisa con el total ya calculado al emitir.
/// </summary>
internal sealed class CreditCheckEffect(SalesApprovals approvals, ISalesStore details, IParameters parameters) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        (SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.Order or SalesDocumentTypes.DebitNote) && document.PartyId is not null;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var needed = await approvals.RequiredCreditAsync(document, cancellationToken);
        if (needed.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(needed.Error);
        }

        if (needed.Value is not { } exceeded)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var error = (SalesParameters.Approval == await parameters.GetAsync(
                SalesParameters.CreditOnExceeded, ParameterScope.Company(document.CompanyId), cancellationToken)
                ? SalesErrors.CreditApprovalRequired
                : SalesErrors.CreditExceeded)
            .With("available", exceeded.Credit.Available).With("requested", exceeded.Amount).With("currency", exceeded.Credit.Currency);
        if (error.Code == SalesErrors.CreditApprovalRequired.Code &&
            (await details.ApprovalsAsync(document.Id, cancellationToken)).Any(a => a.Covers(ApprovalKind.Credit, exceeded.Amount, exceeded.Credit.Currency)))
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        return Result.Failure<IPreparedEffect>(error);
    }
}

/// <summary>Vencimientos de lo que se cobra, con el total definitivo de la emisión.</summary>
internal sealed class InstallmentsEffect(ISalesStore details, IDocumentCurrencies currencies, IBranchCalendar calendar) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.Order or SalesDocumentTypes.DebitNote;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var terms = (await details.GetAsync(document.Id, cancellationToken)).Terms;
        var currency = await currencies.FindAsync(document.CurrencyCode, cancellationToken);
        var date = document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date;
        if (currency is null || date is null)
        {
            return Result.Failure<IPreparedEffect>(currency is null ? DocumentErrors.CurrencyUnknown : DocumentErrors.BranchNotFound);
        }

        var schedule = (terms?.Payment ?? PaymentTerms.Cash)
            .Schedule(date.Value, document.PayableTotal, currency.Currency.DecimalPlaces, currency.Currency.Rounding);
        return Result.Success<IPreparedEffect>(new Prepared(details, schedule));
    }

    private sealed class Prepared(ISalesStore details, IReadOnlyList<(int Number, DateOnly DueDate, decimal Amount)> schedule) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            foreach (var (number, due, amount) in schedule)
            {
                details.Add(Installment.Create(document.Id, number, due, amount));
            }

            // Ya, en la transacción: después de marcarlo emitido la base no deja agregar nada al documento.
            await details.SaveAsync(cancellationToken);
            return Result.Success();
        }
    }
}

/// <summary>Lo que un documento de venta mueve en existencias, por producto real (los kits se abren en sus componentes).</summary>
internal sealed class SalesStockLines(ISalesStore details, ICatalogProductsApi catalog, IInventoryApi inventory)
{
    /// <summary>Líneas de existencias; <see cref="StockLineOf.LineId"/> es la línea del documento de la que sale cada una.</summary>
    public async Task<IReadOnlyList<StockLineOf>> BuildAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await details.GetAsync(document.Id, cancellationToken);
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.ProductId is not null && l.WarehouseId is not null).ToList();
        var products = await catalog.FindManyAsync([.. items.Select(l => l.VariantId ?? l.ProductId!.Value)], cancellationToken);
        var result = new List<StockLineOf>();
        foreach (var line in items)
        {
            var place = new StockPlace(line.WarehouseId!.Value, line.LocationId);
            var productId = line.VariantId ?? line.ProductId!.Value;
            if (!products.TryGetValue(productId, out var product))
            {
                continue;
            }

            if (product.Type == ProductType.Stockable)
            {
                result.Add(new StockLineOf(
                    line.Id,
                    new StockLine(productId, place, line.Quantity, line.Unit) { LotNumber = line.LotNumber, SourceLineId = line.Id },
                    line.QuantityBase));
            }
            else if (product.Type == ProductType.Kit)
            {
                result.AddRange(parts.Components[line.Id].Select(c =>
                {
                    var quantity = decimal.Round(line.QuantityBase * c.QuantityPerKit, 6);
                    return new StockLineOf(line.Id, new StockLine(c.ComponentId, place, quantity, c.Unit) { SourceLineId = line.Id }, quantity);
                }));
            }
        }

        return result;
    }

    /// <summary>
    /// Da lote a las líneas que no lo traen de productos que llevan lotes (ADR-0019): primero lo que el pedido de origen reservó
    /// para ellas, y el resto de lo disponible, primero lo que vence antes. Una línea puede quedar repartida en varios lotes;
    /// las demás no cambian. Con ubicación elegida en la línea, el lote también se elige a mano.
    /// </summary>
    /// <param name="lines">De <see cref="BuildAsync"/>.</param>
    /// <param name="reservedFor">Reservas activas de las que puede despachar cada línea.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<IReadOnlyList<StockLineOf>>> AssignLotsAsync(
        IReadOnlyList<StockLineOf> lines, Func<StockLineOf, IEnumerable<StockReservationState>> reservedFor,
        CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. lines.Select(l => l.Stock.ProductId).Distinct()], cancellationToken);
        var result = new List<(int Index, StockLineOf Line)>();
        var pending = new List<(int Index, StockLineOf Line, decimal Missing)>();
        var used = new Dictionary<Guid, decimal>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Stock.LotNumber is not null || line.Stock.Place.LocationId is not null ||
                !products.TryGetValue(line.Stock.ProductId, out var product) || !product.TracksLots)
            {
                result.Add((i, line));
                continue;
            }

            var missing = line.QuantityBase;
            foreach (var reservation in reservedFor(line).OrderBy(r => r.ExpiresOn ?? DateOnly.MaxValue).ThenBy(r => r.Id))
            {
                var take = Math.Min(reservation.Remaining - used.GetValueOrDefault(reservation.Id), missing);
                if (take <= 0)
                {
                    continue;
                }

                used[reservation.Id] = used.GetValueOrDefault(reservation.Id) + take;
                missing -= take;
                result.Add((i, line.Taking(reservation.Place, reservation.LotNumber, take, product.BaseUnit, reservation.Id)));
            }

            if (missing > 0)
            {
                pending.Add((i, line, missing));
            }
        }

        // Una sugerencia por producto y almacén para todas sus líneas: dos líneas del mismo producto no toman el mismo saldo.
        foreach (var group in pending.GroupBy(p => (p.Line.Stock.ProductId, p.Line.Stock.Place.WarehouseId)))
        {
            var product = products[group.Key.ProductId];
            var total = group.Sum(p => p.Missing);
            var suggested = await inventory.SuggestAsync(
                new StockNeed(group.Key.ProductId, group.Key.WarehouseId, total, product.BaseUnit), cancellationToken);
            if (suggested.IsFailure)
            {
                return Result.Failure<IReadOnlyList<StockLineOf>>(suggested.Error);
            }

            if (suggested.Value.Missing > 0)
            {
                return Result.Failure<IReadOnlyList<StockLineOf>>(InventoryErrors.InsufficientStock
                    .With("sku", product.Sku).With("warehouse", suggested.Value.WarehouseCode).With("unit", product.BaseUnit)
                    .With("available", total - suggested.Value.Missing).With("requested", total));
            }

            var allocations = suggested.Value.Allocations;
            var left = allocations.Select(a => a.Quantity).ToArray();
            var next = 0;
            foreach (var (index, line, missing) in group)
            {
                for (var need = missing; need > 0; next += left[next] == 0 ? 1 : 0)
                {
                    var take = Math.Min(left[next], need);
                    left[next] -= take;
                    need -= take;
                    var place = new StockPlace(group.Key.WarehouseId, allocations[next].LocationId);
                    result.Add((index, line.Taking(place, allocations[next].LotNumber, take, product.BaseUnit, null)));
                }
            }
        }

        return Result.Success<IReadOnlyList<StockLineOf>>([.. result.OrderBy(r => r.Index).Select(r => r.Line)]);
    }
}

/// <param name="QuantityBase">La de <paramref name="Stock"/>, en la unidad base del producto.</param>
internal sealed record StockLineOf(Guid LineId, StockLine Stock, decimal QuantityBase)
{
    /// <summary>El lote se lo dio <see cref="SalesStockLines.AssignLotsAsync"/>: ya sabe de qué reserva sale, si de alguna.</summary>
    public bool LotAssigned { get; private init; }

    /// <summary>Esta línea, por una parte de su cantidad, de un saldo concreto.</summary>
    public StockLineOf Taking(StockPlace place, string? lotNumber, decimal quantityBase, string baseUnit, Guid? reservationId) =>
        new(LineId, Stock with { Place = place, LotNumber = lotNumber, Quantity = quantityBase, Unit = baseUnit, ReservationId = reservationId },
            quantityBase) { LotAssigned = true };
}

/// <summary>Un pedido confirmado aparta sus existencias por los días del parámetro; después se sueltan solas.</summary>
internal sealed class OrderReservationEffect(
    SalesStockLines stock, ISalesStore details, IInventoryApi inventory, IParameters parameters, TimeProvider clock) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => type.Code == SalesDocumentTypes.Order;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var built = await stock.BuildAsync(document, cancellationToken);
        if (built.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var assigned = await stock.AssignLotsAsync(built, _ => [], cancellationToken);
        if (assigned.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(assigned.Error);
        }

        var lines = assigned.Value;
        var days = await parameters.GetAsync(
            SalesParameters.ReservationDays, ParameterScope.Branch(document.CompanyId, document.BranchId), cancellationToken);
        var expiresAt = clock.GetUtcNow().AddDays(days);
        var prepared = await inventory.PrepareAsync(
            StockRequest.Reservation(new StockSource(document.DocumentType, document.Id), [.. lines.Select(l => l.Stock)], expiresAt),
            cancellationToken);
        return prepared.IsSuccess
            ? Result.Success<IPreparedEffect>(new Prepared(details, inventory, prepared.Value, lines, expiresAt))
            : Result.Failure<IPreparedEffect>(prepared.Error);
    }

    private sealed class Prepared(
        ISalesStore details, IInventoryApi inventory, IPreparedStock stock, IReadOnlyList<StockLineOf> lines, DateTimeOffset expiresAt)
        : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var reserved = await inventory.ReserveAsync(stock, transaction, cancellationToken);
            if (reserved.IsFailure)
            {
                return Result.Failure(reserved.Error);
            }

            for (var i = 0; i < lines.Count; i++)
            {
                details.Add(OrderReservation.Create(
                    document.Id, lines[i].LineId, lines[i].Stock.ProductId, reserved.Value.ReservationIds[i], expiresAt));
            }

            await details.SaveAsync(cancellationToken);
            return Result.Success();
        }
    }
}

/// <summary>
/// La factura descuenta existencias (los kits, sus componentes). Si viene de un pedido, toma primero de lo que el pedido
/// reservó para esa línea; el resto, de lo disponible.
/// </summary>
internal sealed class InvoiceStockEffect(SalesStockLines stock, ISalesStore details, IInventoryApi inventory) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => SalesDocumentTypes.IsBill(type.Code);

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var lines = await stock.BuildAsync(document, cancellationToken);
        if (lines.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var sourceLines = (await details.LinksAsync(document.Id, cancellationToken))
            .Where(l => l.Kind == DocumentLinkKinds.Invoice).ToDictionary(l => l.LineId, l => l.SourceLineId);
        List<OrderReservation> reserved = sourceLines.Count == 0
            ? []
            : await details.ReservationsOfLinesAsync([.. sourceLines.Values.Distinct()], cancellationToken);
        var reservations = reserved.ToLookup(r => (r.LineId, r.ProductId));
        IEnumerable<OrderReservation> ReservationsOf(StockLineOf line) =>
            sourceLines.TryGetValue(line.LineId, out var source) ? reservations[(source, line.Stock.ProductId)] : [];

        var states = (await inventory.FindReservationsAsync([.. reserved.Select(r => r.ReservationId)], cancellationToken))
            .ToDictionary(s => s.Id);
        var assigned = await stock.AssignLotsAsync(
            lines,
            line => ReservationsOf(line).Select(r => states.GetValueOrDefault(r.ReservationId))
                .OfType<StockReservationState>().Where(s => s.IsActive && s.Remaining > 0),
            cancellationToken);
        if (assigned.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(assigned.Error);
        }

        // Las de lote ya asignado saben de qué reserva salen; las demás toman la de su línea del pedido, si la hay.
        var withReservations = assigned.Value.Select(l => !l.LotAssigned && ReservationsOf(l).FirstOrDefault() is { } reservation
                ? l.Stock with { ReservationId = reservation.ReservationId }
                : l.Stock)
            .ToList();
        var prepared = await inventory.PrepareAsync(
            StockRequest.Issue(MovementKind.Sale, new StockSource(document.DocumentType, document.Id), withReservations, document.PostingDate),
            cancellationToken);
        return prepared.IsSuccess
            ? Result.Success<IPreparedEffect>(new Prepared(inventory, prepared.Value))
            : Result.Failure<IPreparedEffect>(prepared.Error);
    }

    private sealed class Prepared(IInventoryApi inventory, IPreparedStock stock) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var moved = await inventory.IssueAsync(stock, transaction, cancellationToken);
            return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
        }
    }
}

/// <summary>Cancelar (o anular) un pedido confirmado suelta lo que quede de sus reservas, en la misma transacción.</summary>
internal sealed class ReleaseOrderReservationsEffect(ISalesStore details, IInventoryApi inventory) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        type.Code == SalesDocumentTypes.Order && track == DocumentTrack.Lifecycle && type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken)
    {
        var reservations = (await details.ReservationsAsync(document.Id, cancellationToken)).Select(r => r.ReservationId).ToList();
        return Result.Success<IPreparedEffect>(reservations.Count == 0 ? NothingToApply.Instance : new Prepared(inventory, reservations));
    }

    private sealed class Prepared(IInventoryApi inventory, IReadOnlyCollection<Guid> reservations) : IPreparedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            inventory.ReleaseAsync(reservations, transaction, cancellationToken);
    }
}

/// <summary>Provisional hasta P23: el límite y lo usado que lleva Terceros.</summary>
internal sealed class PartiesCustomerCredit(Erp.Modules.Parties.Contracts.IPartiesApi parties) : ICustomerCreditApi
{
    public async Task<CustomerCredit?> GetAsync(Guid customerId, CancellationToken cancellationToken) =>
        await parties.GetCreditAsync(customerId, cancellationToken) is { } credit
            ? new CustomerCredit(credit.Limit, credit.Currency, credit.Used)
            : null;
}
